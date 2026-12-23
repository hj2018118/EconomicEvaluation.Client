using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EconomicEvaluation.Client.Models;
using EconomicEvaluation.Client.Services.Logging;
using EconomicEvaluation.Client.ViewModels;

namespace EconomicEvaluation.Client.Services;

/// <summary>
/// Chat对话填充服务：负责构建系统提示词（含项目上下文）、解析AI响应中的参数修改、
/// 校验白名单与规则后写入项目结果。LLM调用由调用方（ChatViewModel）完成，
/// 本服务只负责提示词构建与响应解析应用。
/// </summary>
public class ChatFillService
{
    // 项目结果分区查找顺序：确定性定位键名所属分区
    private static readonly string[] ResultSectionOrder =
    {
        "经济指标", "经济指标_结果",
        "投资成本", "投资成本_结果",
        "费用", "费用_结果",
        "效益", "效益_结果",
        "经济分析表",
        "敏感性分析"
    };

    private readonly ProjectDocument _projectDocument;
    private readonly ModificationValidator _validator;

    public ChatFillService(ProjectDocument projectDocument, ParameterValidationService? validationService = null)
    {
        _projectDocument = projectDocument;
        _validator = new ModificationValidator(projectDocument, validationService);
    }

    /// <summary>
    /// 构建聊天系统提示词：角色定义 + 输出规则 + 项目上下文（可修改参数清单）。
    /// </summary>
    public string BuildChatSystemPrompt()
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是经济评价项目助手，帮助用户查询和修改经济评价项目的结果数据。");
        sb.AppendLine();
        sb.AppendLine("【输出规则】");
        sb.AppendLine("1. 当需要修改项目参数时，必须输出一个```json代码块，块内为扁平键值对对象（格式：\"键名\": \"值\"）。");
        sb.AppendLine("2. 键名必须与下方【可修改参数】中的名称完全一致，不得新造键名或修改键名。");
        sb.AppendLine("3. 金额类数值以万元为单位，保留两位小数；数值本身不要带单位文字。");
        sb.AppendLine("4. 普通问答直接用自然语言回答，不要输出JSON代码块。");
        sb.AppendLine("5. 年份范围规则：系统会将参数值写入该参数所有年份列。当用户指定某一年份（如“把2026年建安费改为500”）时，必须先说明该值将应用到所有年份，并取得用户明确确认后才能输出JSON代码块；若用户只想修改单一年份，应说明当前系统不支持按年单独修改，不得输出JSON代码块。");
        sb.AppendLine("6. 修改范围或目标值不明确时，先追问澄清，不要擅自输出JSON代码块。");
        sb.AppendLine("7. 年份标签规则：年份（如“2026年”）由项目信息中的起始时间与计算期决定，禁止输出任何年份类键名的JSON；用户要求修改年份、年度、年份范围时，说明需在项目信息/表格中调整，不得输出JSON代码块。");
        sb.AppendLine();
        sb.AppendLine($"【当前项目】{GetProjectName()}");
        sb.AppendLine();
        sb.AppendLine("【可修改参数】");

        foreach (var (section, keys) in _validator.GetAllowedKeysBySection())
        {
            if (keys.Count == 0)
                continue;
            sb.AppendLine($"- {section}：{string.Join("、", keys)}");
        }

        return sb.ToString();
    }

    /// <summary>
    /// 解析AI响应并应用其中的参数修改：仅识别JSON（围栏代码块或整体JSON对象），
    /// 经白名单与规则校验后写入项目结果，返回应用/拒绝汇总。
    /// </summary>
    public ChatResponse ParseAndApply(string aiResponse)
    {
        var response = new ChatResponse
        {
            AIMessage = aiResponse
        };

        if (string.IsNullOrWhiteSpace(aiResponse))
        {
            response.WarningMessage = "AI未返回有效响应";
            response.IsSuccess = true;
            return response;
        }

        var modifications = ParseAIResponse(aiResponse);

        if (modifications.Count == 0)
        {
            response.WarningMessage = "AI响应中未找到可识别的参数修改";
            response.IsSuccess = true;
            return response;
        }

        foreach (var mod in modifications)
        {
            try
            {
                var validationResult = _validator.Validate(mod);

                if (validationResult.IsValid)
                {
                    ApplyModification(mod);
                    response.AppliedModifications.Add($"{mod.Key} = {mod.Value}");
                }
                else
                {
                    response.RejectedModifications.Add($"{mod.Key}: {validationResult.ErrorMessage}");
                }
            }
            catch (Exception modEx)
            {
                response.RejectedModifications.Add($"{mod.Key}: 处理失败 - {modEx.Message}");
            }
        }

        response.IsSuccess = true;
        response.ModificationSummary = $"已应用 {response.AppliedModifications.Count} 个修改，{response.RejectedModifications.Count} 个被拒绝";

        ClientLogger.Info(
            "chat.parse_apply",
            data: new JsonObject
            {
                ["appliedCount"] = response.AppliedModifications.Count,
                ["rejectedCount"] = response.RejectedModifications.Count
            },
            category: "chat",
            username: UserSession.Username);

        return response;
    }

    /// <summary>
    /// 解析AI响应中的参数修改。仅识别两种JSON形态：
    /// 1. ```json 围栏代码块；2. 整体响应为JSON对象。
    /// 普通文本视为聊天回复，不做键值对兜底匹配（避免误判）。
    /// </summary>
    private List<ParameterModification> ParseAIResponse(string response)
    {
        var modifications = new List<ParameterModification>();

        if (string.IsNullOrWhiteSpace(response))
            return modifications;

        // 1) 优先解析 ```json 围栏代码块
        var jsonMatch = Regex.Match(response, @"```(?:json)?\s*(.*?)\s*```", RegexOptions.Singleline);
        if (jsonMatch.Success)
        {
            TryParseJsonObject(jsonMatch.Groups[1].Value, modifications);
            if (modifications.Count > 0)
                return modifications;
        }

        // 2) 整体响应为JSON对象时直接解析
        var trimmed = response.Trim();
        if (trimmed.StartsWith("{") && trimmed.EndsWith("}"))
        {
            TryParseJsonObject(trimmed, modifications);
        }

        return modifications;
    }

    private static void TryParseJsonObject(string jsonStr, List<ParameterModification> modifications)
    {
        try
        {
            var json = JsonNode.Parse(jsonStr) as JsonObject;
            if (json == null)
                return;

            foreach (var kvp in json)
            {
                var key = kvp.Key?.Trim();
                var value = kvp.Value?.ToString()?.Trim();

                if (!string.IsNullOrWhiteSpace(key))
                    modifications.Add(new ParameterModification(key, value ?? ""));
            }
        }
        catch (Exception)
        {
            // JSON解析失败时视为普通聊天回复，不抛出
        }
    }

    private void ApplyModification(ParameterModification mod)
    {
        var section = GetResultSection(mod.Key)
            ?? throw new InvalidOperationException($"项目结果中不存在 '{mod.Key}'，不支持通过 chat 新建条目");

        _projectDocument.FillProjectResult(section, new Dictionary<string, object?>
        {
            [mod.Key] = mod.Value
        });
    }

    /// <summary>
    /// 确定性查找键名所属分区：遍历项目结果各分区，返回第一个包含该键的分区名；
    /// 未找到时返回 null（chat 不支持新建条目，避免凭空写入错误分区）。
    /// </summary>
    private string? GetResultSection(string key)
    {
        var resultNode = _projectDocument.GetProjectResultNode();

        foreach (var sectionName in ResultSectionOrder)
        {
            if (resultNode[sectionName] is JsonObject sectionObj && sectionObj.ContainsKey(key))
                return sectionName;
        }

        foreach (var sectionName in ResultSectionOrder)
        {
            if (resultNode[sectionName] is JsonObject sectionObj)
            {
                foreach (var kvp in sectionObj)
                {
                    if (string.Equals(kvp.Key?.Trim(), key, StringComparison.OrdinalIgnoreCase))
                        return sectionName;
                }
            }
        }

        return null;
    }

    private string GetProjectName()
    {
        try
        {
            var name = _projectDocument.Root["项目信息"]?["项目名称"]?.ToString();
            return string.IsNullOrWhiteSpace(name) ? "未命名项目" : name.Trim();
        }
        catch
        {
            return "未命名项目";
        }
    }
}

public record ParameterModification(string Key, string Value);

/// <summary>
/// 参数修改校验器：白名单（仅允许项目结果中已存在的键）+ 数值规则校验。
/// </summary>
public class ModificationValidator
{
    private readonly ProjectDocument _projectDocument;
    private readonly HashSet<string> _allowedKeys;
    private readonly ParameterValidationService? _validationService;

    public ModificationValidator(ProjectDocument projectDocument, ParameterValidationService? validationService = null)
    {
        _projectDocument = projectDocument;
        _allowedKeys = new HashSet<string>(GetAllowedKeys());
        _validationService = validationService;
    }

    private Dictionary<string, ValidationRuleInfo> BuildValidationRules()
    {
        return new Dictionary<string, ValidationRuleInfo>(StringComparer.OrdinalIgnoreCase)
        {
            ["内部收益率"] = new ValidationRuleInfo(ValidationType.Range, 0, 100),
            ["IRR"] = new ValidationRuleInfo(ValidationType.Range, 0, 100),
            ["净现值"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
            ["投资回收期"] = new ValidationRuleInfo(ValidationType.NonNegativeInteger),
            ["动态回收期"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
            ["效费比"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
            ["累计净现值"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
            ["建安费"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
            ["第二部分费用"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
            ["第三部分费用"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
            ["养护费"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
            ["降低运营成本"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
            ["交通量"] = new ValidationRuleInfo(ValidationType.NonNegativeInteger),
            ["项目计算期"] = new ValidationRuleInfo(ValidationType.PositiveInteger),
            ["项目投资期"] = new ValidationRuleInfo(ValidationType.PositiveInteger),
            ["项目起始时间"] = new ValidationRuleInfo(ValidationType.PositiveInteger),
            ["折现率"] = new ValidationRuleInfo(ValidationType.Range, 0, 100),
            ["调整费率"] = new ValidationRuleInfo(ValidationType.NonNegativeNumber),
        };
    }

    /// <summary>
    /// 按分区返回允许修改的键名清单（用于系统提示词的项目上下文）。
    /// </summary>
    public Dictionary<string, List<string>> GetAllowedKeysBySection()
    {
        var resultNode = _projectDocument.GetProjectResultNode();
        var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var sectionName in new[] { "经济指标", "经济指标_结果", "投资成本", "投资成本_结果", "费用", "费用_结果", "效益", "效益_结果", "经济分析表", "敏感性分析" })
        {
            if (resultNode[sectionName] is not JsonObject sectionObj)
                continue;

            var list = new List<string>();
            foreach (var kvp in sectionObj)
            {
                var key = kvp.Key?.Trim();
                if (!string.IsNullOrWhiteSpace(key) && !list.Contains(key))
                    list.Add(key);
            }

            if (list.Count > 0)
                sections[sectionName] = list;
        }

        return sections;
    }

    private IEnumerable<string> GetAllowedKeys()
    {
        var resultNode = _projectDocument.GetProjectResultNode();

        foreach (var sectionName in new[] { "经济指标", "经济指标_结果", "投资成本", "投资成本_结果", "费用", "费用_结果", "效益", "效益_结果", "经济分析表", "敏感性分析" })
        {
            if (resultNode[sectionName] is JsonObject sectionObj)
            {
                foreach (var kvp in sectionObj)
                    yield return kvp.Key;
            }
        }

        if (resultNode.ContainsKey("总计"))
        {
            yield return "总计";
        }
    }

    public ValidationResult Validate(ParameterModification mod)
    {
        if (string.IsNullOrWhiteSpace(mod.Key))
            return ValidationResult.Fail("键名不能为空");

        var normalizedKey = mod.Key.Trim();
        if (!_allowedKeys.Contains(normalizedKey))
        {
            var suggestion = FindSimilarKey(normalizedKey);
            if (suggestion != null)
                return ValidationResult.Fail($"键名 '{normalizedKey}' 不存在或不可修改。是否想修改 '{suggestion}'？");
            return ValidationResult.Fail($"键名 '{normalizedKey}' 不存在或不可修改");
        }

        var validationResult = ValidateValueWithRule(normalizedKey, mod.Value);
        if (!validationResult.IsValid)
            return validationResult;

        return ValidationResult.Allow();
    }

    private string? FindSimilarKey(string key)
    {
        foreach (var allowedKey in _allowedKeys)
        {
            if (allowedKey.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                key.Contains(allowedKey, StringComparison.OrdinalIgnoreCase))
            {
                return allowedKey;
            }
        }
        return null;
    }

    private ValidationResult ValidateValueWithRule(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ValidationResult.Success();

        if (_validationService != null)
        {
            var result = _validationService.Validate(key, value);
            if (!result.IsValid)
            {
                return ValidationResult.Fail(result.ErrorMessage ?? $"参数校验失败: {key}");
            }
            return ValidationResult.Success();
        }

        return ValidateValueFormat(key, value);
    }

    private ValidationResult ValidateValueFormat(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ValidationResult.Success();

        if (key.Contains("率") && (key.Contains("折现") || key.Contains("收益") || key.Contains("IRR")))
        {
            var numStr = value.TrimEnd('%');
            if (double.TryParse(numStr, out var d) && d >= 0 && d <= 100)
                return ValidationResult.Success();
            return ValidationResult.Fail($"{key}应在0-100之间");
        }

        if (key.Contains("期") || key.Contains("年"))
        {
            if (int.TryParse(value, out var i) && i >= 0)
                return ValidationResult.Success();
            return ValidationResult.Fail($"{key}应为非负整数");
        }

        if (key.Contains("投资") || key.Contains("成本") || key.Contains("效益") || key.Contains("净现值"))
        {
            if (double.TryParse(value, out var d) && d >= 0)
                return ValidationResult.Success();
            return ValidationResult.Fail($"{key}应为非负数值");
        }

        if (key.Contains("比"))
        {
            if (double.TryParse(value, out var r) && r >= 0)
                return ValidationResult.Success();
            return ValidationResult.Fail($"{key}应为非负数值");
        }

        return ValidationResult.Success();
    }
}

public enum ValidationType
{
    PositiveInteger,
    NonNegativeInteger,
    NonNegativeNumber,
    Range
}

public class ValidationRuleInfo
{
    public ValidationType Type { get; }
    public double MinValue { get; }
    public double MaxValue { get; }

    public ValidationRuleInfo(ValidationType type, double min = double.MinValue, double max = double.MaxValue)
    {
        Type = type;
        MinValue = min;
        MaxValue = max;
    }

    public ValidationResult Validate(string fieldName, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return ValidationResult.Success();

        return Type switch
        {
            ValidationType.PositiveInteger => ValidatePositiveInteger(fieldName, value),
            ValidationType.NonNegativeInteger => ValidateNonNegativeInteger(fieldName, value),
            ValidationType.NonNegativeNumber => ValidateNonNegativeNumber(fieldName, value),
            ValidationType.Range => ValidateRange(fieldName, value),
            _ => ValidationResult.Success()
        };
    }

    private ValidationResult ValidatePositiveInteger(string fieldName, string value)
    {
        if (!int.TryParse(value, out var num))
            return ValidationResult.Fail($"{fieldName}应为正整数");

        if (num <= 0)
            return ValidationResult.Fail($"{fieldName}应大于0");

        return ValidationResult.Success();
    }

    private ValidationResult ValidateNonNegativeInteger(string fieldName, string value)
    {
        if (!int.TryParse(value, out var num))
            return ValidationResult.Fail($"{fieldName}应为非负整数");

        if (num < 0)
            return ValidationResult.Fail($"{fieldName}应大于等于0");

        return ValidationResult.Success();
    }

    private ValidationResult ValidateNonNegativeNumber(string fieldName, string value)
    {
        if (!double.TryParse(value, out var num))
            return ValidationResult.Fail($"{fieldName}应为数值");

        if (num < 0)
            return ValidationResult.Fail($"{fieldName}应大于等于0");

        return ValidationResult.Success();
    }

    private ValidationResult ValidateRange(string fieldName, string value)
    {
        var numStr = value.TrimEnd('%');
        if (!double.TryParse(numStr, out var num))
            return ValidationResult.Fail($"{fieldName}应为数值");

        if (num < MinValue || num > MaxValue)
            return ValidationResult.Fail($"{fieldName}应在{MinValue}-{MaxValue}之间");

        return ValidationResult.Success();
    }
}

public class ChatResponse
{
    public bool IsSuccess { get; set; }
    public string? AIMessage { get; set; }
    public List<string> AppliedModifications { get; set; } = new();
    public List<string> RejectedModifications { get; set; } = new();
    public string? ErrorMessage { get; set; }
    public string? WarningMessage { get; set; }
    public string? ModificationSummary { get; set; }
}