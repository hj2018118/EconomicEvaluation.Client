using System;
using System.Collections.Generic;
using System.Globalization;

namespace EconomicEvaluation.Client.Models;

// 公式计算器静态类，负责将数学表达式字符串转换为逆波兰表达式并求值，支持变量替换
internal static class FormulaEvaluator
{
    // 词法单元类型枚举，标识token的种类
    private enum TokenType
    {
        Number,     // 数字字面量
        Identifier, // 标识符（变量名）
        Operator,  // 运算符（+、-、*、/等）
        LParen,     // 左括号(
        RParen      // 右括号)
    }

    // 词法单元结构体，存储token的类型、文本内容和数字值（仅数字类型有效）
    private readonly struct Token
    {
        // token的类型
        public TokenType Type { get; }
        // token的原始文本字符串
        public string Text { get; }
        // 数字类型token的数值，非数字类型该值无意义
        public double Number { get; }

        // 构造函数，初始化token的各个属性
        public Token(TokenType type, string text, double number = 0)
        {
            Type = type;
            Text = text;
            Number = number;
        }
    }

    /// <summary>
    /// 尝试计算表达式的值，支持变量替换
    /// </summary>
    /// <param name="expression">待计算的数学表达式字符串</param>
    /// <param name="variables">变量字典，键为变量名，值为对应的数值</param>
    /// <param name="result">输出的计算结果，计算失败则为0</param>
    /// <returns>计算成功返回true，失败返回false</returns>
    public static bool TryEvaluate(string expression, IReadOnlyDictionary<string, double> variables, out double result)
    {
        // 初始化输出结果为0
        result = 0;
        // 第一步：对表达式进行词法分析，生成token列表（传入变量表以支持变量名最长匹配）
        var tokens = Tokenize(expression, variables);
        // token列表为空，词法分析失败，返回false
        if (tokens.Count == 0)
            return false;
        // 第二步：将中缀表达式的token列表转换为后缀表达式（逆波兰表达式RPN）
        if (!TryToRpn(tokens, out var rpn))
            return false;
        // 第三步：计算逆波兰表达式的值，返回计算结果
        return TryEvalRpn(rpn, variables, out result);
    }

    /// <summary>
    /// 词法分析方法，将表达式字符串转换为token列表
    /// </summary>
    /// <param name="expr">待分析的表达式字符串</param>
    /// <param name="variables">变量表，用于在标识符位置优先最长匹配已知变量名</param>
    /// <returns>生成的token列表，分析失败返回空列表</returns>
    private static List<Token> Tokenize(string expr, IReadOnlyDictionary<string, double> variables)
    {
        // 初始化token列表用于存储分析结果
        var list = new List<Token>();
        // 预处理输入表达式：null转为空字符串后去除首尾空白字符
        var s = (expr ?? "").Trim();
        // 预处理后字符串为空，直接返回空列表
        if (s.Length == 0)
            return list;

        // 遍历表达式字符串的每个字符，索引i记录当前处理位置
        for (var i = 0; i < s.Length;)
        {
            // 获取当前索引的字符
            var ch = s[i];
            // 当前字符是空白字符，索引加1跳过，继续处理下一个字符
            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            // 当前字符是左括号'('，创建左括号token加入列表，索引加1
            if (ch == '(')
            {
                list.Add(new Token(TokenType.LParen, "("));
                i++;
                continue;
            }
            // 当前字符是右括号')'，创建右括号token加入列表，索引加1
            if (ch == ')')
            {
                list.Add(new Token(TokenType.RParen, ")"));
                i++;
                continue;
            }
            // 当前字符是四则运算符（+、-、*、/），创建运算符token加入列表，索引加1
            if (ch is '+' or '-' or '*' or '/')
            {
                list.Add(new Token(TokenType.Operator, ch.ToString()));
                i++;
                continue;
            }

            // 当前字符是数字或小数点，开始拼接数字字面量
            if (char.IsDigit(ch) || ch == '.')
            {
                // 记录数字的起始索引
                var start = i;
                // 索引后移，继续读取后续的数字或小数点
                i++;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.'))
                    i++;
                // 截取从起始索引到当前索引的子串，即为完整的数字文本
                var text = s[start..i];
                // 尝试将数字文本解析为双精度浮点数，解析失败则返回空列表
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
                    return new List<Token>();
                // 创建数字类型token加入列表，继续下一个字符的处理
                list.Add(new Token(TokenType.Number, text, num));
                continue;
            }

            // 以上情况都不匹配，视为标识符（变量名），开始拼接标识符
            {
                // 优先对已知变量名做最长匹配：参数名可能包含全角括号或斜杠
                //（如"收费交通量（辆/日）"），必须整体作为一个标识符取出，
                // 否则会被斜杠截断而无法与变量字典匹配
                if (TryMatchLongestVariable(s, i, variables, out var varLen))
                {
                    list.Add(new Token(TokenType.Identifier, s.Substring(i, varLen)));
                    i += varLen;
                    continue;
                }

                // 记录标识符的起始索引
                var start = i;
                // 索引后移，读取后续的字符，直到遇到分隔符（空白、括号、运算符）
                i++;
                while (i < s.Length)
                {
                    var c = s[i];
                    // 遇到空白字符、括号或四则运算符，停止拼接标识符
                    if (char.IsWhiteSpace(c))
                        break;
                    if (c == '(' || c == ')' || c is '+' or '-' or '*' or '/')
                        break;
                    i++;
                }
                // 截取从起始索引到当前索引的子串，去除首尾空白得到标识符文本
                var id = s[start..i].Trim();
                // 标识符非空则创建标识符token加入列表
                if (id.Length > 0)
                    list.Add(new Token(TokenType.Identifier, id));
            }
        }

        // 词法分析完成，返回生成的token列表
        return list;
    }

    /// <summary>
    /// 尝试从字符串s的start位置最长匹配一个已知变量名
    /// </summary>
    /// <param name="s">待匹配的表达式字符串</param>
    /// <param name="start">匹配起始索引</param>
    /// <param name="variables">变量表，键为变量名</param>
    /// <param name="length">匹配到的变量名长度，未匹配时为0</param>
    /// <returns>匹配成功返回true，否则返回false</returns>
    private static bool TryMatchLongestVariable(string s, int start, IReadOnlyDictionary<string, double> variables, out int length)
    {
        // 初始化匹配长度为0
        length = 0;
        // 遍历所有变量名，保留从start位置开始能完整匹配的最长变量名
        // 最长匹配可避免短变量名是长变量名前缀时产生错误切分
        foreach (var key in variables.Keys)
        {
            if (key.Length > length &&
                s.Length >= start + key.Length &&
                string.CompareOrdinal(s, start, key, 0, key.Length) == 0)
                length = key.Length;
        }
        // 匹配到至少一个变量名返回true
        return length > 0;
    }

    /// <summary>
    /// 获取运算符的优先级，优先级越高数值越大
    /// </summary>
    /// <param name="op">运算符文本</param>
    /// <returns>运算符的优先级数值</returns>
    private static int Precedence(string op)
    {
        return op switch
        {
            // 单目负号优先级最高
            "u-" => 3,
            // 乘除优先级次之
            "*" => 2,
            "/" => 2,
            // 加减优先级最低
            "+" => 1,
            "-" => 1,
            // 未知运算符优先级为0
            _ => 0
        };
    }

    /// <summary>
    /// 判断运算符是否为右结合性（仅单目负号为右结合）
    /// </summary>
    /// <param name="op">运算符文本</param>
    /// <returns>是右结合性返回true，否则返回false</returns>
    private static bool RightAssociative(string op) => string.Equals(op, "u-", StringComparison.Ordinal);

    /// <summary>
    /// 将中缀表达式的token列表转换为逆波兰表达式（RPN），使用Shunting-yard算法
    /// </summary>
    /// <param name="tokens">中缀表达式的token列表</param>
    /// <param name="output">输出的逆波兰表达式token列表</param>
    /// <returns>转换成功返回true，失败返回false</returns>
    private static bool TryToRpn(IReadOnlyList<Token> tokens, out List<Token> output)
    {
        // 初始化输出列表，容量与输入token列表一致
        output = new List<Token>(tokens.Count);
        // 运算符栈，用于临时存储运算符和左括号
        var ops = new Stack<Token>();

        // 记录前一个处理的token，用于判断单目运算符
        Token? prev = null;
        // 遍历所有输入的token
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            switch (t.Type)
            {
                // 当前token是数字或标识符，直接加入输出列表
                case TokenType.Number:
                case TokenType.Identifier:
                    output.Add(t);
                    prev = t;
                    break;
                // 当前token是运算符
                case TokenType.Operator:
                {
                    // 获取当前运算符的原始文本
                    var opText = t.Text;
                    // 判断是否为单目运算符：前一个token是null、运算符或左括号时，当前的负号为单目负号
                    var isUnary = prev is null || prev.Value.Type is TokenType.Operator or TokenType.LParen;
                    // 是单目负号，将运算符文本标记为"u-"
                    if (isUnary && opText == "-")
                        opText = "u-";

                    // 创建运算符token
                    var op = new Token(TokenType.Operator, opText);
                    // 当栈顶存在运算符，比较优先级并弹出到输出列表
                    while (ops.Count > 0 && ops.Peek().Type == TokenType.Operator)
                    {
                        // 获取栈顶运算符的文本
                        var top = ops.Peek().Text;
                        // 当前运算符的优先级
                        var p1 = Precedence(opText);
                        // 栈顶运算符的优先级
                        var p2 = Precedence(top);
                        // 栈顶运算符优先级更高，或优先级相等且当前运算符不是右结合，弹出栈顶运算符到输出列表
                        if (p2 > p1 || (p2 == p1 && !RightAssociative(opText)))
                            output.Add(ops.Pop());
                        else
                            break;
                    }
                    // 将当前运算符压入栈
                    ops.Push(op);
                    prev = op;
                    break;
                }
                // 当前token是左括号，直接压入栈
                case TokenType.LParen:
                    ops.Push(t);
                    prev = t;
                    break;
                // 当前token是右括号，弹出栈中运算符到输出列表，直到遇到左括号
                case TokenType.RParen:
                    while (ops.Count > 0 && ops.Peek().Type != TokenType.LParen)
                        output.Add(ops.Pop());
                    // 栈为空或栈顶不是左括号，说明括号不匹配，转换失败
                    if (ops.Count == 0 || ops.Peek().Type != TokenType.LParen)
                        return false;
                    // 弹出栈顶的左括号，不加入输出列表
                    ops.Pop();
                    prev = t;
                    break;
                // 遇到未知类型的token，转换失败
                default:
                    return false;
            }
        }

        // 所有token处理完成，弹出栈中剩余的所有运算符到输出列表
        while (ops.Count > 0)
        {
            var t = ops.Pop();
            // 栈中还剩余括号，说明括号不匹配，转换失败
            if (t.Type is TokenType.LParen or TokenType.RParen)
                return false;
            output.Add(t);
        }

        // 转换成功，返回true
        return true;
    }

    /// <summary>
    /// 计算逆波兰表达式的值
    /// </summary>
    /// <param name="rpn">逆波兰表达式的token列表</param>
    /// <param name="vars">变量字典，用于替换标识符</param>
    /// <param name="result">输出的计算结果，计算失败则为0</param>
    /// <returns>计算成功返回true，失败返回false</returns>
    private static bool TryEvalRpn(IReadOnlyList<Token> rpn, IReadOnlyDictionary<string, double> vars, out double result)
    {
        // 初始化输出结果为0
        result = 0;
        // 操作数栈，用于存储计算过程中的数值
        var stack = new Stack<double>();
        // 遍历逆波兰表达式的所有token
        foreach (var t in rpn)
        {
            // 当前token是数字，直接压入栈
            if (t.Type == TokenType.Number)
            {
                stack.Push(t.Number);
                continue;
            }
            // 当前token是标识符，从变量字典中取值压入栈
            if (t.Type == TokenType.Identifier)
            {
                // 变量不存在，计算失败
                if (!vars.TryGetValue(t.Text, out var v))
                    return false;
                stack.Push(v);
                continue;
            }
            // 当前token是运算符，执行对应的计算
            if (t.Type == TokenType.Operator)
            {
                // 处理单目负号运算符
                if (t.Text == "u-")
                {
                    // 栈中元素不足1个，操作数不足，计算失败
                    if (stack.Count < 1)
                        return false;
                    // 弹出栈顶元素取反后压回栈
                    stack.Push(-stack.Pop());
                    continue;
                }

                // 处理双目运算符，栈中元素不足2个，操作数不足，计算失败
                if (stack.Count < 2)
                    return false;
                // 弹出栈顶的第二个操作数（栈的弹出顺序是先右后左）
                var b = stack.Pop();
                // 弹出栈顶的第一个操作数
                var a = stack.Pop();
                // 根据运算符执行计算，除零错误返回NaN，将结果压入栈
                stack.Push(t.Text switch
                {
                    "+" => a + b,
                    "-" => a - b,
                    "*" => a * b,
                    "/" => b == 0 ? double.NaN : a / b,
                    _ => double.NaN
                });
                continue;
            }
            // 遇到未知类型的token，计算失败
            return false;
        }

        // 计算完成后栈中元素数量不是1，说明表达式格式错误，计算失败
        if (stack.Count != 1)
            return false;
        // 弹出栈中最后的结果
        result = stack.Pop();
        // 结果不是NaN或无穷大，计算成功返回true，否则返回false
        return !(double.IsNaN(result) || double.IsInfinity(result));
    }
}
