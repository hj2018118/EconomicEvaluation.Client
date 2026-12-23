using System.Collections.Generic;
using System.Text.Json.Nodes;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.Services;

// 参数校验服务类，负责管理和执行项目参数的验证规则
public class ParameterValidationService
{
    // 存储所有字段的验证规则字典，键为字段名称，值为验证规则描述
    private Dictionary<string, string> _validationRules;

    // 静态只读默认规则字典，包含系统预定义的常用字段验证规则
// private static readonly Dictionary<string, string> DefaultRules = new Dictionary<string, string>
// {
//     ["项目计算期"] = "应为正整数",       // 项目计算周期必须是大于0的整数
//     ["项目投资期"] = "应为正整数",       // 项目投资周期必须是大于0的整数
//     ["项目起始时间"] = "应为正整数",     // 项目起始年份/时间必须是大于0的整数
//     ["折现率"] = "应为0-100之间的数值",  // 折现率必须在0到100的范围内
//     ["折现率（%）"] = "应为0-100之间的数值", // 百分比格式的折现率同样需在0-100之间
//     ["建安费"] = "应为非负数值",         // 建筑安装费用不能为负数
//     ["第二部分费用"] = "应为非负数值",   // 第二部分其他费用不能为负数
//     ["第三部分费用"] = "应为非负数值",   // 第三部分预备费用不能为负数
//     ["调整费率"] = "应为非负数值",       // 费用调整系数不能为负数
//     ["交通量"] = "应为非负整数"          // 交通流量必须是大于等于0的整数
// };

    // 默认构造函数，初始化时加载所有默认规则
    public ParameterValidationService()
    {
        //_validationRules = new Dictionary<string, string>(DefaultRules);
    }

    // 带自定义规则的构造函数，若传入规则为null则使用默认规则
    public ParameterValidationService(Dictionary<string, string> validationRules)
    {
        //_validationRules = validationRules ?? new Dictionary<string, string>();//(DefaultRules);
    }

    // 从项目文档中加载自定义规则，覆盖默认规则
    public void LoadRulesFromProject(ProjectDocument projectDocument)
    {
        // 先以默认规则为基础创建新的规则字典
        //var rules = new Dictionary<string, string>(DefaultRules);
        var rules = new Dictionary<string, string>();

        // 从项目的各个核心模块中加载自定义规则
        LoadRulesFromSection(rules, projectDocument.Root["项目信息"] as JsonObject);   // 项目基本信息模块
        LoadRulesFromSection(rules, projectDocument.Root["投资成本"] as JsonObject); // 投资成本模块
        LoadRulesFromSection(rules, projectDocument.Root["费用"] as JsonObject);      // 运营费用模块
        LoadRulesFromSection(rules, projectDocument.Root["效益"] as JsonObject);     // 收益模块

        // 从工作流配置中加载规则，处理动态字段的规则映射
        LoadRulesFromWorkflow(projectDocument, rules);

        // 将合并后的规则赋值给服务的规则字典
        _validationRules = rules;
    }

    // 从指定的JSON节点中加载参数校验规则，合并到总规则字典中
    private void LoadRulesFromSection(Dictionary<string, string> rules, JsonObject? section)
    {
        // 如果当前节点为空，直接返回
        if (section == null)
            return;

        // 检查当前节点下是否有直接定义的参数校验规则
        if (section["参数校验规则"] is JsonObject validationRulesObj)
        {
            // 遍历所有自定义规则，覆盖或新增到总规则中
            foreach (var kvp in validationRulesObj)
            {
                rules[kvp.Key] = kvp.Value?.ToString() ?? "";
            }
        }

        // 遍历当前节点下的所有子节点，检查子节点中是否也定义了校验规则
        foreach (var item in section)
        {
            if (item.Value is JsonObject itemObj)
            {
                // 如果子节点中定义了参数校验规则，同样合并到总规则中
                if (itemObj["参数校验规则"] is JsonObject itemRules)
                {
                    foreach (var kvp in itemRules)
                    {
                        rules[kvp.Key] = kvp.Value?.ToString() ?? "";
                    }
                }
            }
        }
    }

    // 从工作流配置中加载规则，处理步骤节点和动态字段的规则映射
    private void LoadRulesFromWorkflow(ProjectDocument projectDocument, Dictionary<string, string> rules)
    {
        // 获取项目根节点下的项目信息节点
        var info = projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
            return;

        // 获取项目信息中的填充节点（工作流配置节点）
        var fillNode = info["填充节点"] as JsonObject;
        if (fillNode == null)
            return;

        // 先加载填充节点本身定义的全局工作流规则
        if (fillNode["参数校验规则"] is JsonObject workflowRules)
        {
            foreach (var kvp in workflowRules)
            {
                rules[kvp.Key] = kvp.Value?.ToString() ?? "";
            }
        }

        // 获取工作流的步骤列表节点
        var steps = fillNode["steps"] as JsonObject;
        if (steps == null)
            return;

        // 遍历工作流中的每一个步骤
        foreach (var step in steps)
        {
            if (step.Value is JsonObject stepObj)
            {
                // 加载当前步骤节点下定义的专属校验规则
                if (stepObj["参数校验规则"] is JsonObject stepRules)
                {
                    foreach (var kvp in stepRules)
                    {
                        rules[kvp.Key] = kvp.Value?.ToString() ?? "";
                    }
                }

                // 处理步骤中的动态字段定义，将通用规则映射到具体字段名
                var fieldDefinitions = stepObj["字段定义"] as JsonArray;
                if (fieldDefinitions != null)
                {
                    foreach (var fieldDef in fieldDefinitions)
                    {
                        if (fieldDef is JsonObject fieldObj)
                        {
                            // 获取字段的显示名称和规则键（关联的通用规则名）
                            var fieldName = fieldObj["名称"]?.ToString();
                            var ruleKey = fieldObj["规则键"]?.ToString();

                            // 只有当字段名和规则键都不为空时才进行映射
                            if (!string.IsNullOrEmpty(fieldName) && !string.IsNullOrEmpty(ruleKey))
                            {
                                // 如果规则字典中存在该通用规则，就将规则应用到具体字段上
                                if (rules.TryGetValue(ruleKey, out var rule))
                                {
                                    rules[fieldName] = rule;
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    // 从直接传入的JSON对象中加载规则，覆盖默认规则
    public void LoadRulesFromJson(JsonObject rulesJson)
    {
        // 先以默认规则为基础创建新规则字典
        //var rules = new Dictionary<string, string>(DefaultRules);
        var rules = new Dictionary<string, string>();

        // 遍历传入的JSON规则，合并到新规则字典中
        foreach (var kvp in rulesJson)
        {
            rules[kvp.Key] = kvp.Value?.ToString() ?? "";
        }

        // 更新服务的规则字典
        _validationRules = rules;
    }

    // 对外提供的核心验证方法，验证指定字段的值是否符合其规则
    public ValidationResult Validate(string fieldName, object? value)
    {
        // 如果值为null，直接返回验证通过（空值不做校验）
        if (value == null)
            return ValidationResult.Success();

        // 统一将值转换为字符串，处理JsonNode类型和普通对象类型
        var valueStr = value is JsonNode jsonNode ? jsonNode.ToString() : value.ToString() ?? "";

        // 如果当前字段没有定义验证规则，直接返回验证通过
        if (!_validationRules.TryGetValue(fieldName, out var rule))
            return ValidationResult.Success();

        // 根据规则类型执行具体的验证逻辑
        return ValidateByRule(fieldName, valueStr, rule);
    }

    // 根据规则字符串匹配对应的验证方法
    private ValidationResult ValidateByRule(string fieldName, string valueStr, string rule)
    {
        return rule switch
        {
            // 精确匹配固定规则，调用对应的验证方法
            "应为正整数" => ValidatePositiveInteger(fieldName, valueStr),
            "应为非负整数" => ValidateNonNegativeInteger(fieldName, valueStr),
            "应为非负数值" => ValidateNonNegativeNumber(fieldName, valueStr),
            "应为0-100之间的数值" => ValidateZeroToHundred(fieldName, valueStr),
            // 无法精确匹配的规则，进入动态规则解析逻辑
            _ => ParseDynamicRule(fieldName, valueStr, rule)
        };
    }

    // 解析动态规则，处理模糊匹配和自定义范围的规则
    private ValidationResult ParseDynamicRule(string fieldName, string valueStr, string rule)
    {
        // 前缀匹配，只要规则以指定字符串开头就调用对应验证方法，兼容规则的扩展写法
        if (rule.StartsWith("应为正整数"))
            return ValidatePositiveInteger(fieldName, valueStr);

        if (rule.StartsWith("应为非负整数"))
            return ValidateNonNegativeInteger(fieldName, valueStr);

        if (rule.StartsWith("应为非负数值"))
            return ValidateNonNegativeNumber(fieldName, valueStr);

        if (rule.StartsWith("应为数值"))
            return ValidateNumber(fieldName, valueStr);

        // 使用正则表达式匹配自定义范围的规则，例如"应为10-50之间的数值"
        var rangeMatch = System.Text.RegularExpressions.Regex.Match(rule, @"应为(\d+)-(\d+)之间的数值");
        if (rangeMatch.Success)
        {
            // 解析正则匹配到的最小值和最大值
            if (int.TryParse(rangeMatch.Groups[1].Value, out var min) &&
                int.TryParse(rangeMatch.Groups[2].Value, out var max))
            {
                // 调用范围验证方法
                return ValidateRange(fieldName, valueStr, min, max);
            }
        }

        // 无法解析的规则，默认返回验证通过
        return ValidationResult.Success();
    }

    // 验证输入是否为正整数（大于0的整数）
    private ValidationResult ValidatePositiveInteger(string fieldName, string value)
    {
        // 空值或空白字符验证不通过
        if (string.IsNullOrWhiteSpace(value))
            return ValidationResult.Fail($"{fieldName}不能为空");

        // 无法转换为整数的输入验证不通过
        if (!int.TryParse(value, out var num))
            return ValidationResult.Fail($"{fieldName}应为正整数");

        // 数值小于等于0的输入验证不通过
        if (num <= 0)
            return ValidationResult.Fail($"{fieldName}应大于0");

        // 所有验证条件通过
        return ValidationResult.Success();
    }

    // 验证输入是否为非负整数（大于等于0的整数）
    private ValidationResult ValidateNonNegativeInteger(string fieldName, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ValidationResult.Fail($"{fieldName}不能为空");

        if (!int.TryParse(value, out var num))
            return ValidationResult.Fail($"{fieldName}应为非负整数");

        // 数值小于0的输入验证不通过
        if (num < 0)
            return ValidationResult.Fail($"{fieldName}应大于等于0");

        return ValidationResult.Success();
    }

    // 验证输入是否为非负数值（大于等于0的任意数字，支持小数）
    private ValidationResult ValidateNonNegativeNumber(string fieldName, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ValidationResult.Fail($"{fieldName}不能为空");

        if (!double.TryParse(value, out var num))
            return ValidationResult.Fail($"{fieldName}应为数值");

        if (num < 0)
            return ValidationResult.Fail($"{fieldName}应大于等于0");

        return ValidationResult.Success();
    }

    // 仅验证输入是否为合法数值，不限制数值范围
    private ValidationResult ValidateNumber(string fieldName, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ValidationResult.Fail($"{fieldName}不能为空");

        // 只需验证能否转换为double类型，无需判断数值大小
        if (!double.TryParse(value, out _))
            return ValidationResult.Fail($"{fieldName}应为数值");

        return ValidationResult.Success();
    }

    // 验证输入是否在0到100之间，支持带百分号的输入格式
    private ValidationResult ValidateZeroToHundred(string fieldName, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ValidationResult.Fail($"{fieldName}不能为空");

        // 去除字符串末尾的百分号，兼容"5%"这样的百分比输入格式
        var cleanValue = value.TrimEnd('%');

        if (!double.TryParse(cleanValue, out var num))
            return ValidationResult.Fail($"{fieldName}应为0-100之间的数值");

        if (num < 0 || num > 100)
            return ValidationResult.Fail($"{fieldName}应在0-100之间");

        return ValidationResult.Success();
    }

    // 验证输入是否在指定的数值范围内（min到max之间）
    private ValidationResult ValidateRange(string fieldName, string value, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ValidationResult.Fail($"{fieldName}不能为空");

        if (!double.TryParse(value, out var num))
            return ValidationResult.Fail($"{fieldName}应为数值");

        if (num < min || num > max)
            return ValidationResult.Fail($"{fieldName}应在{min}-{max}之间");

        return ValidationResult.Success();
    }

    // 检查指定字段是否存在对应的验证规则
    public bool HasRule(string fieldName)
    {
        return _validationRules.ContainsKey(fieldName);
    }

    // 获取所有验证规则的副本，防止外部修改内部规则字典
    public Dictionary<string, string> GetAllRules()
    {
        return new Dictionary<string, string>(_validationRules);
    }

    // 添加或更新指定字段的验证规则
    public void AddRule(string fieldName, string rule)
    {
        _validationRules[fieldName] = rule;
    }

    // 移除指定字段的验证规则
    public void RemoveRule(string fieldName)
    {
        _validationRules.Remove(fieldName);
    }

    // 清空所有验证规则
    public void ClearRules()
    {
        _validationRules.Clear();
    }
}

// 验证结果类，封装验证的状态和错误信息
public class ValidationResult
{
    // 验证是否通过
    public bool IsValid { get; }
    // 错误信息，验证通过时为null
    public string? ErrorMessage { get; }

    // 构造函数，初始化验证结果
    public ValidationResult(bool isValid, string? errorMessage)
    {
        IsValid = isValid;
        ErrorMessage = errorMessage;
    }

    // 静态方法：创建验证成功的结果
    public static ValidationResult Success() => new(true, null);
    // 静态方法：创建验证失败的结果，传入错误信息
    public static ValidationResult Fail(string message) => new(false, message);
    // 静态方法：创建允许通过的结果（同Success，语义化区分）
    public static ValidationResult Allow() => new(true, null);
}
