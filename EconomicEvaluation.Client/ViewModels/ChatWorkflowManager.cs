using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace EconomicEvaluation.Client.ViewModels;

public class ChatWorkflowManager
{
    // 存储传入的工作流配置JSON字符串，只读不可修改
    private readonly string _workflowJson;
    // 标记工作流配置是否已完成初始化，线程安全通过锁保护
    private bool _isInitialized;
    // 线程同步锁对象，用于保护多线程下共享状态的修改，避免竞态条件
    private readonly object _lockObj = new object();
    // 错误发生时触发的事件，携带错误描述字符串，允许为空（无订阅者时不执行）
    public event Action<string>? OnError;
    // 初始化完成时触发的事件，无需传递参数
    public event Action? OnInitialized;

    // 构造函数：传入工作流配置JSON，初始化基础状态并启动异步加载流程
    public ChatWorkflowManager(string workflowJson)
    {
        // 保存传入的工作流JSON字符串
        _workflowJson = workflowJson;
        // 先初始化空的配置对象，避免未加载时访问空引用
        Config = new WorkflowConfig();
        // 丢弃异步加载的Task引用，使用异步初始化模式（fire-and-forget，内部已处理异常）
        _ = LoadWorkflowConfigAsync();
    }

    // 公开的工作流配置属性，仅内部可修改，外部只读访问
    public WorkflowConfig Config { get; private set; }

    // 公开的初始化状态只读属性，返回当前是否已完成配置加载
    public bool IsInitialized => _isInitialized;

    // 异步加载并解析工作流配置的核心方法，处理解析流程、异常捕获和状态更新
    private async Task LoadWorkflowConfigAsync()
    {
        // 存储解析完成的工作流配置对象，初始为空
        WorkflowConfig? cfg = null;
        // 存储解析过程中捕获的异常，初始为空
        Exception? error = null;

        try
        {
            // 调用异步解析方法，等待JSON解析完成并获取配置对象
            cfg = await ParseWorkflowConfigAsync(_workflowJson);
        }
        catch (Exception ex)
        {
            // 捕获解析过程中所有异常，保存到error变量后续处理
            error = ex;
        }

        // 加锁保护共享状态的修改，确保多线程下只有一个线程能更新Config和_isInitialized
        lock (_lockObj)
        {
            // 如果解析成功cfg不为空则使用解析结果，否则初始化新的空配置对象
            Config = cfg ?? new WorkflowConfig();
            // 标记初始化已完成，无论解析是否成功都将状态设为已初始化
            _isInitialized = true;
        }

        // 锁释放后触发事件，避免在锁内执行用户自定义逻辑导致死锁
        if (error != null)
        {
            // 如果有异常，触发错误事件，拼接中文错误提示和异常消息
            OnError?.Invoke($"加载工作流配置失败: {error.Message}");
        }
        // 触发初始化完成事件，通知订阅者配置已加载完成
        OnInitialized?.Invoke();
    }

    // 异步包装的配置解析方法，将同步解析逻辑放到后台线程执行，避免阻塞UI线程
    private static async Task<WorkflowConfig> ParseWorkflowConfigAsync(string json)
    {
        // 使用Task.Run将同步解析方法调度到线程池，实现异步执行效果
        return await Task.Run(() => ParseWorkflowConfig(json));
    }

    // 核心同步解析方法：将输入的JSON字符串解析为强类型的WorkflowConfig对象
    private static WorkflowConfig ParseWorkflowConfig(string json)
    {
        // 创建JSON文档对象，using语句确保解析完成后释放非托管资源
        using var doc = JsonDocument.Parse(json);
        // 获取JSON的根元素，作为解析的入口点
        var root = doc.RootElement;

        // 尝试从根元素中提取符合格式的工作流元素，如果找不到则返回空配置对象
        if (!TryGetWorkflowElement(root, out var workflowElement))
        {
            return new WorkflowConfig();
        }

        // 初始化工作流配置对象，设置默认值并解析基础字段
        var cfg = new WorkflowConfig
        {
            // 初始化工流ID为空字符串，后续从_meta中读取
            WorkflowId = "",
            // 初始化工作流版本为空字符串，后续从_meta中读取
            WorkflowVersion = "",
            // 架构版本默认设为1，支持后续根据字段定义升级到2
            SchemaVersion = 1,
            // 年份控制功能默认关闭，后续如果存在按年字段会自动开启
            YearControlEnabled = false,
            // 从工作流元素中读取模板名称，使用JsonHelper处理不存在的情况
            TemplateName = JsonHelper.GetJsonProperty(workflowElement, "模板名称"),
            // 从工作流元素中读取模板描述
            TemplateDescription = JsonHelper.GetJsonProperty(workflowElement, "模板描述"),
            // 从工作流元素中读取对话初始提示文本
            InitialPrompt = JsonHelper.GetJsonProperty(workflowElement, "初始提示"),
            // 从工作流元素中读取流程完成提示文本
            CompletionPrompt = JsonHelper.GetJsonProperty(workflowElement, "完成提示"),
            // 初始化步骤列表为空，后续解析参数收集流程填充
            Steps = new List<WorkflowStep>(),
            // 初始化校验规则字典，使用 Ordinal 字符串比较确保大小写敏感匹配
            ValidationRules = new Dictionary<string, string>(StringComparer.Ordinal)
        };

        // 尝试读取工作流元素中的_meta元数据节点，必须是对象类型才继续解析
        if (workflowElement.TryGetProperty("_meta", out var metaEl) && metaEl.ValueKind == JsonValueKind.Object)
        {
            // 从元数据中读取工作流唯一ID
            cfg.WorkflowId = JsonHelper.GetJsonProperty(metaEl, "workflowId");
            // 从元数据中读取工作流版本号
            cfg.WorkflowVersion = JsonHelper.GetJsonProperty(metaEl, "version");
            // 从元数据中读取架构版本，如果不存在或不是数字则保持默认值1
            cfg.SchemaVersion = metaEl.TryGetProperty("schemaVersion", out var svEl) && svEl.ValueKind == JsonValueKind.Number ? svEl.GetInt32() : 1;
            // 从元数据中读取年份控制开关的布尔值
            cfg.YearControlEnabled = JsonHelper.GetBooleanProperty(metaEl, "yearControlEnabled");
        }

        // 尝试读取工作流元素中的"参数校验规则"节点，必须是对象类型才继续解析
        if (workflowElement.TryGetProperty("参数校验规则", out var rulesEl) && rulesEl.ValueKind == JsonValueKind.Object)
        {
            // 遍历校验规则节点的所有属性，每个属性对应一个字段的校验规则
            foreach (var p in rulesEl.EnumerateObject())
            {
                // 仅处理值为字符串类型的规则，忽略其他类型的无效规则
                if (p.Value.ValueKind == JsonValueKind.String)
                {
                    // 提取规则字符串并去除首尾空白字符
                    var rule = (p.Value.GetString() ?? "").Trim();
                    // 只有当字段名和规则内容都不为空时，才将规则加入校验字典
                    if (!string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(rule))
                        cfg.ValidationRules[p.Name] = rule;
                }
            }
        }

        // 尝试读取工作流元素中的"参数收集流程"节点，必须是数组类型才继续解析
        if (workflowElement.TryGetProperty("参数收集流程", out var stepsElement) && stepsElement.ValueKind == JsonValueKind.Array)
        {
            // 初始化步骤列表，容量设为数组长度避免动态扩容开销
            var steps = new List<WorkflowStep>(stepsElement.GetArrayLength());
            // 标记是否存在Schema2规范的字段定义，用于升级架构版本
            bool hasAnySchema2FieldDefs = false;
            // 标记是否存在任何一个按年存储的字段，用于自动开启年份控制
            bool hasAnyPerYearField = false;

            // 遍历步骤数组中的每个元素，逐个解析为强类型的WorkflowStep对象
            foreach (var stepElement in stepsElement.EnumerateArray())
            {
                // 跳过非对象类型的无效步骤元素
                if (stepElement.ValueKind != JsonValueKind.Object)
                    continue;

                // 调用步骤解析方法，传入当前步骤元素和当前架构版本，解析为强类型步骤
                var step = ParseWorkflowStep(stepElement, cfg.SchemaVersion);
                // 将解析完成的步骤加入步骤列表
                steps.Add(step);

                // 如果当前步骤包含字段定义，说明存在Schema2的字段定义
                if (step.Fields.Count > 0)
                {
                    // 标记存在Schema2字段，后续需要升级架构版本
                    hasAnySchema2FieldDefs = true;
                    // 检查当前步骤的字段中是否有按年存储的字段，如果有则标记全局存在按年字段
                    if (step.Fields.Any(f => f.PerYear))
                        hasAnyPerYearField = true;
                }
            }

            // 将解析完成的步骤列表赋值给配置对象的Steps属性
            cfg.Steps = steps;

            // 如果存在任何Schema2的字段定义，处理架构版本和年份控制的自动升级
            if (hasAnySchema2FieldDefs)
            {
                // 如果当前架构版本小于2，自动升级到2以支持字段定义功能
                if (cfg.SchemaVersion < 2)
                    cfg.SchemaVersion = 2;
                // 如果年份控制未开启，但存在按年字段，自动开启年份控制功能
                if (!cfg.YearControlEnabled && hasAnyPerYearField)
                    cfg.YearControlEnabled = true;
            }
        }

        // 返回解析完成的工作流配置对象
        return cfg;
    }

    // 解析JSON元素为工作流步骤对象，处理步骤的基础属性、字段定义、必填参数和可选参数的解析
    private static WorkflowStep ParseWorkflowStep(JsonElement stepElement, int schemaVersion)
    {
        // 初始化工作流步骤对象，设置基础属性和默认值
        var step = new WorkflowStep
        {
            // 读取步骤序号：如果存在"步骤"属性且为数字类型则解析数值，否则默认设为0
            Step = stepElement.TryGetProperty("步骤", out var stepNumElement) && stepNumElement.ValueKind == JsonValueKind.Number ? stepNumElement.GetInt32() : 0,
            // 读取步骤的参数名称，通过JsonHelper处理属性不存在的情况
            ParameterName = JsonHelper.GetJsonProperty(stepElement, "参数名称"),
            // 读取步骤的提示文本，用于前端展示的引导语
            PromptText = JsonHelper.GetJsonProperty(stepElement, "提示文本"),
            // 读取步骤对应的后台计算项标识，用于关联计算逻辑
            CorrespondingCalcItem = JsonHelper.GetJsonProperty(stepElement, "对应计算项"),
            // 读取是否启用可选提示的布尔值，控制是否展示附加提示文本
            OptionalPromptEnabled = JsonHelper.GetBooleanProperty(stepElement, "可选prompt"),
            // 初始化为空的必填参数列表，后续解析JSON数组填充
            RequiredParameters = new List<string>(),
            // 初始化为空的可选参数列表，后续解析JSON数组填充
            OptionalParameters = new List<string>(),
            // 初始化为空的字段定义列表，后续解析Schema2的字段配置填充
            Fields = new List<WorkflowFieldDefinition>()
        };

        // 尝试读取步骤中的"字段定义"节点，必须是数组类型才继续解析
        if (stepElement.TryGetProperty("字段定义", out var fieldsEl) && fieldsEl.ValueKind == JsonValueKind.Array)
        {
            // 初始化字段列表，容量设为数组长度避免动态扩容开销
            var fields = new List<WorkflowFieldDefinition>(fieldsEl.GetArrayLength());
            // 遍历字段定义数组中的每个元素，逐个解析为强类型字段对象
            foreach (var fEl in fieldsEl.EnumerateArray())
            {
                // 调用字段解析方法，解析当前JSON元素为字段定义对象
                var field = ParseFieldDefinition(fEl);
                // 仅将解析成功的非空字段对象加入列表
                if (field != null)
                    fields.Add(field);
            }
            // 将解析完成的字段列表赋值给步骤对象的Fields属性
            step.Fields = fields;
        }

        // 尝试读取步骤中的"必填参数"节点，必须是数组类型才继续解析
        if (stepElement.TryGetProperty("必填参数", out var requiredParamsElement) && requiredParamsElement.ValueKind == JsonValueKind.Array)
        {
            // 遍历必填参数数组中的每个元素，提取参数名称
            foreach (var paramElement in requiredParamsElement.EnumerateArray())
            {
                // 跳过非字符串类型的无效参数元素
                if (paramElement.ValueKind != JsonValueKind.String)
                    continue;
                // 提取参数名称字符串，处理空值并去除首尾空白字符
                var s = (paramElement.GetString() ?? "").Trim();
                // 仅将非空的有效参数名称加入必填参数列表
                if (!string.IsNullOrWhiteSpace(s))
                    step.RequiredParameters.Add(s);
            }
        }

        // 尝试读取步骤中的"可选参数"节点，必须是数组类型才继续解析
        if (stepElement.TryGetProperty("可选参数", out var optionalParamsElement) && optionalParamsElement.ValueKind == JsonValueKind.Array)
        {
            // 遍历可选参数数组中的每个元素，提取参数名称
            foreach (var paramElement in optionalParamsElement.EnumerateArray())
            {
                // 跳过非字符串类型的无效参数元素
                if (paramElement.ValueKind != JsonValueKind.String)
                    continue;
                // 提取参数名称字符串，处理空值并去除首尾空白字符
                var s = (paramElement.GetString() ?? "").Trim();
                // 仅将非空的有效参数名称加入可选参数列表
                if (!string.IsNullOrWhiteSpace(s))
                    step.OptionalParameters.Add(s);
            }
        }

        // 返回解析完成的工作流步骤对象
        return step;
    }

    // 解析JSON元素为WorkflowFieldDefinition字段定义对象，处理字段的所有属性解析，解析失败返回null
    private static WorkflowFieldDefinition? ParseFieldDefinition(JsonElement fEl)
    {
        // 首先判断输入的JSON元素是否为对象类型，不是对象则直接返回null（无效的字段定义）
        if (fEl.ValueKind != JsonValueKind.Object)
            return null;

        // 从JSON元素中读取字段的"名称"属性，通过JsonHelper处理属性不存在或空值的情况
        var name = JsonHelper.GetJsonProperty(fEl, "名称");
        // 如果字段名称为空或仅含空白字符，该字段定义无效，返回null
        if (string.IsNullOrWhiteSpace(name))
            return null;

        // 读取字段的"类型"属性，记录字段的数据类型（如string、number等）
        var type = JsonHelper.GetJsonProperty(fEl, "类型");
        // 读取字段的"规则键"属性，用于关联全局校验规则字典中的校验规则
        var ruleKey = JsonHelper.GetJsonProperty(fEl, "规则键");
        // 读取字段的"按年"布尔属性，标记该字段是否需要按年份维度存储数据
        var perYear = JsonHelper.GetBooleanProperty(fEl, "按年");
        // 读取字段的"年份范围"属性，指定该字段支持的年份区间，仅对按年字段有效
        var yearRange = JsonHelper.GetJsonProperty(fEl, "年份范围");

        // 调用ParseFieldTargets方法解析该字段的所有绑定目标，处理目标的序列化格式
        var targets = ParseFieldTargets(fEl);

        // 所有属性解析完成，构造并返回强类型的WorkflowFieldDefinition对象
        return new WorkflowFieldDefinition
        {
            // 赋值字段名称，已通过非空校验
            Name = name,
            // 类型为空时默认设为string类型，兼容未指定类型的旧格式字段
            Type = string.IsNullOrWhiteSpace(type) ? "string" : type,
            // 规则键为空时返回null，标识该字段无关联的全局校验规则
            RuleKey = string.IsNullOrWhiteSpace(ruleKey) ? null : ruleKey,
            // 赋值按年存储标记
            PerYear = perYear,
            // 年份范围为空时返回null，标识该字段未指定年份范围
            YearRange = string.IsNullOrWhiteSpace(yearRange) ? null : yearRange,
            // 赋值解析完成的绑定目标列表
            Targets = targets
        };
    }

    // 解析字段的绑定目标列表，支持单目标（对象）和多目标（数组）两种JSON格式，返回解析完成的目标列表
    private static List<WorkflowFieldTarget> ParseFieldTargets(JsonElement fEl)
    {
        // 初始化空的目标列表，作为方法的返回值，无论是否解析到目标都返回空列表而非null
        var targets = new List<WorkflowFieldTarget>();

        // 尝试从当前字段的JSON元素中读取"目标"属性，不存在则直接返回空列表
        if (!fEl.TryGetProperty("目标", out var tgEl))
            return targets;

        // 判断目标属性的类型：如果是单个对象，解析为单目标
        if (tgEl.ValueKind == JsonValueKind.Object)
        {
            // 调用TryParseTarget解析单个目标对象，解析成功则加入目标列表
            if (TryParseTarget(tgEl, out var t))
                targets.Add(t);
        }
        // 如果目标属性是数组类型，遍历数组元素逐个解析
        else if (tgEl.ValueKind == JsonValueKind.Array)
        {
            // 遍历数组中的每个元素，处理多目标绑定的场景
            foreach (var tEl in tgEl.EnumerateArray())
            {
                // 跳过数组中非对象类型的无效元素，避免解析异常
                if (tEl.ValueKind != JsonValueKind.Object)
                    continue;
                // 解析当前数组元素为目标对象，成功则加入列表
                if (TryParseTarget(tEl, out var t))
                    targets.Add(t);
            }
        }

        // 返回解析完成的所有有效目标列表
        return targets;
    }

    // 尝试将JSON元素解析为字段绑定目标对象，解析成功返回true，否则返回false
    private static bool TryParseTarget(JsonElement el, out WorkflowFieldTarget target)
    {
        // 初始化输出参数，创建空的目标对象避免空引用
        target = new WorkflowFieldTarget();
        // 如果输入的JSON元素不是对象类型，直接返回解析失败
        if (el.ValueKind != JsonValueKind.Object)
            return false;
        // 读取目标类型属性，不存在则返回空字符串
        var kind = el.TryGetProperty("kind", out var kEl) ? (kEl.GetString() ?? "") : "";
        // 对类型字符串进行空值处理并去除首尾空白字符
        kind = (kind ?? "").Trim();
        // 如果类型字符串为空，解析失败返回false
        if (string.IsNullOrWhiteSpace(kind))
            return false;
        // 将解析到的类型赋值给目标对象的Kind属性
        target.Kind = kind;

        // 判断是否为项目信息类型的绑定目标，使用大小写敏感的字符串比较
        if (string.Equals(kind, "projectInfo", StringComparison.Ordinal))
        {
            // 读取绑定的键属性，不存在则返回空字符串
            target.Key = el.TryGetProperty("key", out var keyEl) ? (keyEl.GetString() ?? "") : "";
            // 对键字符串进行空值处理并去除首尾空白字符
            target.Key = (target.Key ?? "").Trim();
            // 键不为空则解析成功，返回true，否则返回false
            return !string.IsNullOrWhiteSpace(target.Key);
        }

        // 判断是否为按年参数类型的绑定目标，使用大小写敏感的字符串比较
        if (string.Equals(kind, "byYearParam", StringComparison.Ordinal))
        {
            // 读取分区属性，不存在则返回空字符串
            target.Section = el.TryGetProperty("section", out var sEl) ? (sEl.GetString() ?? "") : "";
            // 读取条目属性，不存在则返回空字符串
            target.Item = el.TryGetProperty("item", out var iEl) ? (iEl.GetString() ?? "") : "";
            // 读取参数名属性，不存在则返回空字符串
            target.Param = el.TryGetProperty("param", out var pEl) ? (pEl.GetString() ?? "") : "";
            // 对分区字符串进行空值处理并去除首尾空白字符
            target.Section = (target.Section ?? "").Trim();
            // 对条目字符串进行空值处理并去除首尾空白字符
            target.Item = (target.Item ?? "").Trim();
            // 对参数名字符串进行空值处理并去除首尾空白字符
            target.Param = (target.Param ?? "").Trim();
            // 三个必填属性都不为空则解析成功，返回true，否则返回false
            return !string.IsNullOrWhiteSpace(target.Section) && !string.IsNullOrWhiteSpace(target.Item) && !string.IsNullOrWhiteSpace(target.Param);
        }

        // 所有支持的类型都不匹配，解析失败返回false
        return false;
    }

    // 获取工作流的初始提示文本，直接返回配置中的初始提示
    public string GetInitialPrompt()
    {
        return Config.InitialPrompt;
    }

    // 获取工作流的总步骤数量，返回步骤列表的长度
    public int GetTotalSteps()
    {
        return Config.Steps.Count;
    }

    // 根据索引尝试获取步骤对象，索引越界则返回null
    public WorkflowStep? TryGetStepByIndex(int index)
    {
        // 检查索引是否小于0或超过步骤列表长度，越界则返回null
        if (index < 0 || index >= Config.Steps.Count)
            return null;
        // 索引有效，返回对应位置的步骤对象
        return Config.Steps[index];
    }

    // 根据索引获取步骤的标题字符串，用于前端展示步骤进度
    public string GetStepTitle(int index)
    {
        // 尝试获取指定索引的步骤对象
        var step = TryGetStepByIndex(index);
        // 步骤不存在则返回空字符串
        if (step is null)
            return "";
        // 获取工作流的总步骤数
        var total = GetTotalSteps();
        // 步骤序号优先使用步骤自身定义的Step属性，不存在则使用索引+1作为默认序号
        var stepNo = step.Step > 0 ? step.Step : (index + 1);
        // 拼接步骤标题，格式为"当前步骤/总步骤：参数名称"
        var title = $"{stepNo}/{total}步：{(step.ParameterName ?? "").Trim()}";
        // 返回拼接完成的标题字符串
        return title;
    }

    /// <summary>
    /// 根据步骤索引获取该步骤的提示文本，处理索引越界和空值情况
    /// </summary>
    /// <param name="index">要获取提示的步骤索引（从0开始）</param>
    /// <returns>处理后的提示文本，无有效提示则返回空字符串</returns>
    public string GetStepPrompt(int index)
    {
        // 尝试获取指定索引的步骤对象，索引无效时返回null
        var step = TryGetStepByIndex(index);
        // 安全获取步骤的提示文本，步骤不存在则返回空字符串，同时去除首尾空白字符
        return (step?.PromptText ?? "").Trim();
    }

    /// <summary>
    /// 获取指定步骤中所有缺失的必填字段，用于前端表单校验和提示
    /// </summary>
    /// <param name="projectRoot">项目数据的根JSON节点，用于读取已填写的字段值</param>
    /// <param name="index">要检查的步骤索引（从0开始）</param>
    /// <returns>缺失的必填字段列表，无缺失则返回空只读列表</returns>
    public IReadOnlyList<WorkflowFormField> GetMissingRequiredFieldsForStep(System.Text.Json.Nodes.JsonNode projectRoot, int index)
    {
        // 尝试获取指定索引的步骤对象
        var step = TryGetStepByIndex(index);
        // 步骤不存在或该步骤没有必填参数时，直接返回空数组
        if (step is null || step.RequiredParameters.Count == 0)
            return Array.Empty<WorkflowFormField>();

        // 收集项目根节点下所有键值对，按字段名称聚合所有叶子节点的值
        var values = CollectAllLeafValuesByKey(projectRoot);
        // 初始化结果列表，存储所有缺失的必填字段
        var result = new List<WorkflowFormField>();
        // 遍历当前步骤的所有必填参数字段
        foreach (var field in step.RequiredParameters)
        {
            // 跳过空的字段名称，避免无效处理
            if (string.IsNullOrWhiteSpace(field))
                continue;

            // 初始化字段缺失标记为true（默认缺失）
            var missing = true;
            // 尝试从已收集的值中获取当前字段的所有值，且列表不为空
            if (values.TryGetValue(field, out var list) && list.Count > 0)
            {
                // 检查该字段的所有值是否都为缺失状态，全部缺失则标记为true
                missing = list.All(v => IsMissingValue(v));
            }

            // 字段未缺失则跳过，不加入结果列表
            if (!missing)
                continue;

            // 尝试获取当前字段的校验规则，无规则则用空字符串
            var rule = TryGetRuleForField(field) ?? "";
            // 将缺失的字段包装为WorkflowFormField对象，添加到结果列表
            // 传入字段名（去空白）、校验规则、是否为数字类型字段
            result.Add(new WorkflowFormField(field.Trim(), rule, IsNumericField(field)));
        }

        // 将结果列表转为只读列表返回，保护内部集合不被外部修改
        return result;
    }

    /// <summary>
    /// 判断字段名称是否对应数字类型字段，根据字段名的关键词识别
    /// </summary>
    /// <param name="fieldName">要判断的字段名称</param>
    /// <returns>是数字类型字段返回true，否则返回false，默认空名称返回true</returns>
    private static bool IsNumericField(string fieldName)
    {
        // 处理输入的字段名称，去除首尾空白字符，处理null情况
        var name = (fieldName ?? "").Trim();
        // 空字段名称默认按数字类型处理（兼容未知字段的基础校验）
        if (string.IsNullOrWhiteSpace(name))
            return true;

        // 字段名称包含"名称"关键词，属于文本类型，返回false
        if (name.Contains("名称", StringComparison.Ordinal))
            return false;
        // 字段名称为"项目类型"，属于枚举文本类型，返回false
        if (string.Equals(name, "项目类型", StringComparison.Ordinal))
            return false;
        // 字段名称为"是否进行敏感性分析"，属于布尔类型，返回false
        if (string.Equals(name, "是否进行敏感性分析", StringComparison.Ordinal))
            return false;
        // 字段名称包含"不确定因素"，属于文本描述类型，返回false
        if (name.Contains("不确定因素", StringComparison.Ordinal))
            return false;

        // 所有非文本/布尔类型的字段默认按数字类型处理，返回true
        return true;
    }

    /// <summary>
    /// 检查整个工作流的所有步骤中是否存在任何缺失的必填字段
    /// </summary>
    /// <param name="projectRoot">项目数据的根JSON节点，用于读取已填写的字段值</param>
    /// <returns>存在任何缺失的必填字段返回true，全部填写完成返回false</returns>
    public bool HasAnyMissingRequired(System.Text.Json.Nodes.JsonNode projectRoot)
    {
        // 获取工作流的总步骤数量
        var total = GetTotalSteps();
        // 遍历所有步骤的索引，逐个检查每个步骤
        for (int i = 0; i < total; i++)
        {
            // 如果当前步骤存在缺失的必填字段（缺失列表长度大于0）
            if (GetMissingRequiredFieldsForStep(projectRoot, i).Count > 0)
                // 立即返回true，说明存在缺失的必填字段
                return true;
        }
        // 所有步骤都检查完成，没有发现缺失的必填字段，返回false
        return false;
    }

    /// <summary>
    /// 尝试根据字段名称获取对应的校验规则，支持精确匹配和后缀模糊匹配
    /// </summary>
    /// <param name="fieldName">要获取规则的字段名称</param>
    /// <returns>找到的校验规则字符串，未找到则返回null</returns>
    public string? TryGetRuleForField(string fieldName)
    {
        // 处理输入的字段名称，去除首尾空白字符，处理null情况
        var key = (fieldName ?? "").Trim();
        // 如果处理后的字段名称为空，直接返回null
        if (string.IsNullOrWhiteSpace(key))
            return null;

        // 首先尝试精确匹配：检查校验规则字典中是否存在完全相同的键
        if (Config.ValidationRules.TryGetValue(key, out var exact))
            // 精确匹配成功，返回对应的规则字符串
            return exact;

        // 精确匹配失败，遍历所有校验规则尝试模糊匹配
        foreach (var kv in Config.ValidationRules)
        {
            // 处理当前规则的键，去除首尾空白字符，处理null情况
            var token = (kv.Key ?? "").Trim();
            // 如果当前规则的键为空，跳过该无效规则
            if (string.IsNullOrWhiteSpace(token))
                continue;

            // 在字段名称中查找规则键的位置，使用大小写敏感的比较
            var idx = key.IndexOf(token, StringComparison.Ordinal);
            // 如果规则键不在字段名称中，跳过该规则
            if (idx < 0)
                continue;

            // 计算规则键在字段名称中的结束位置
            var end = idx + token.Length;
            // 如果规则键正好是字段名称的后缀（结束位置等于字段名称总长度）
            if (end == key.Length)
                // 模糊匹配成功，返回当前规则的字符串
                return kv.Value;

            // 获取规则键结束位置的下一个字符，用于检查分隔符
            var next = key[end];
            // 检查下一个字符是否是常见的分隔符（括号、冒号、空格、逗号等）
            if (next is '（' or '(' or '）' or ')' or ':' or '：' or ' ' or '\t' or '，' or ',' or '/' or '\\')
                // 符合分隔符条件，模糊匹配成功，返回当前规则的字符串
                return kv.Value;
        }

        // 所有规则都尝试过，未找到匹配的校验规则，返回null
        return null;
    }

    /// <summary>
    /// 尝试验证输入的字段值是否符合该字段的校验规则
    /// </summary>
    /// <param name="fieldName">要验证的字段名称</param>
    /// <param name="input">用户输入的字段值</param>
    /// <param name="error">验证失败时返回的错误信息，成功则为空字符串</param>
    /// <returns>验证通过返回true，验证失败返回false</returns>
    public bool TryValidateInput(string fieldName, string? input, out string error)
    {
        // 初始化错误信息为空字符串
        error = "";
        // 处理输入的字段值，去除首尾空白字符，处理null情况
        var value = (input ?? "").Trim();
        // 如果处理后的字段值为空（仅含空白字符或输入为空）
        if (string.IsNullOrWhiteSpace(value))
        {
            // 设置错误信息为"不能为空。"
            error = "不能为空。";
            // 验证失败，返回false
            return false;
        }

        // 获取当前字段对应的校验规则
        var rule = TryGetRuleForField(fieldName);
        // 如果未找到有效的校验规则，默认验证通过
        if (string.IsNullOrWhiteSpace(rule))
            return true;

        // 检查规则是否为"应为正整数"
        if (string.Equals(rule, "应为正整数", StringComparison.Ordinal))
        {
            // 尝试将输入解析为整数，如果解析失败或者数值小于等于0
            if (!int.TryParse(value, out var i) || i <= 0)
            {
                // 设置错误信息为规则字符串
                error = rule;
                // 验证失败，返回false
                return false;
            }
            // 解析成功且数值符合要求，验证通过
            return true;
        }

        // 检查规则是否为"应为非负整数"
        if (string.Equals(rule, "应为非负整数", StringComparison.Ordinal))
        {
            // 尝试将输入解析为整数，如果解析失败或者数值小于0
            if (!int.TryParse(value, out var i) || i < 0)
            {
                // 设置错误信息为规则字符串
                error = rule;
                // 验证失败，返回false
                return false;
            }
            // 解析成功且数值符合要求，验证通过
            return true;
        }

        // 检查规则是否为"应为非负数值"
        if (string.Equals(rule, "应为非负数值", StringComparison.Ordinal))
        {
            // 尝试将输入解析为双精度浮点数，如果解析失败或者数值小于0
            if (!double.TryParse(value, out var d) || d < 0)
            {
                // 设置错误信息为规则字符串
                error = rule;
                // 验证失败，返回false
                return false;
            }
            // 解析成功且数值符合要求，验证通过
            return true;
        }

        // 检查规则是否为"应为0-100之间的数值"
        if (string.Equals(rule, "应为0-100之间的数值", StringComparison.Ordinal))
        {
            // 尝试将输入解析为双精度浮点数，如果解析失败或者数值不在0-100区间内
            if (!double.TryParse(value, out var d) || d < 0 || d > 100)
            {
                // 设置错误信息为规则字符串
                error = rule;
                // 验证失败，返回false
                return false;
            }
            // 解析成功且数值符合要求，验证通过
            return true;
        }

        // 所有规则都不匹配，默认验证通过
        return true;
    }

    /// <summary>
    /// 尝试从JSON根元素中提取工作流配置元素，支持多种JSON结构的兼容解析
    /// </summary>
    /// <param name="root">JSON的根元素</param>
    /// <param name="workflowElement">输出解析到的工作流元素，解析失败则为根元素本身</param>
    /// <returns>成功找到有效的工作流元素返回true，否则返回false</returns>
    private static bool TryGetWorkflowElement(JsonElement root, out JsonElement workflowElement)
    {
        // 初始化输出的工作流元素为根元素，作为默认值
        workflowElement = root;
        // 如果根元素不是对象类型，无法解析工作流，返回false
        if (root.ValueKind != JsonValueKind.Object)
            return false;

        // 检查根元素是否直接包含工作流的核心属性（模板名称、参数收集流程、工作流）
        if (root.TryGetProperty("模板名称", out _) || 
            root.TryGetProperty("参数收集流程", out _) ||
            root.TryGetProperty("工作流", out _))
        {
            // 根元素本身就是工作流配置，返回true
            return true;
        }

        // 检查根元素中是否存在"chat提示工作流"属性，且该属性是对象类型
        if (root.TryGetProperty("chat提示工作流", out workflowElement) && workflowElement.ValueKind == JsonValueKind.Object)
        {
            // 找到嵌套的工作流配置，返回true
            return true;
        }

        // 检查根元素中是否存在"项目信息"属性，且该属性是对象类型
        if (root.TryGetProperty("项目信息", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            // 在项目信息对象中检查是否存在"chat提示工作流"属性，且该属性是对象类型
            if (info.TryGetProperty("chat提示工作流", out workflowElement) && workflowElement.ValueKind == JsonValueKind.Object)
            {
                // 找到嵌套在项目信息中的工作流配置，返回true
                return true;
            }
        }

        // 所有可能的工作流位置都检查过，未找到有效的工作流配置，返回false
        return false;
    }

    /// <summary>
    /// 遍历JSON节点树，收集所有叶子节点的值，按节点键名分组聚合
    /// </summary>
    /// <param name="node">要遍历的JSON根节点</param>
    /// <returns>字典，键为节点键名，值为该键名下所有叶子节点的值列表</returns>
    private static Dictionary<string, List<string?>> CollectAllLeafValuesByKey(System.Text.Json.Nodes.JsonNode node)
    {
        // 初始化结果字典，使用Ordinal比较器保证键的大小写敏感匹配
        var result = new Dictionary<string, List<string?>>(StringComparer.Ordinal);
        // 创建栈用于迭代式遍历树结构，避免递归深度溢出问题
        var stack = new Stack<System.Text.Json.Nodes.JsonNode?>();
        // 将根节点压入栈，开始遍历
        stack.Push(node);

        // 当栈中还有未处理的节点时持续循环
        while (stack.Count > 0)
        {
            // 弹出栈顶的节点进行处理
            var n = stack.Pop();
            // 如果节点为空，跳过当前循环，处理下一个节点
           if (n is null)
                continue;

            // 判断当前节点是否为JSON对象类型（键值对集合）
            if (n is System.Text.Json.Nodes.JsonObject obj)
            {
                // 遍历对象中的所有键值对
                foreach (var kv in obj)
                {
                    // 获取当前键名，处理空值为空字符串
                    var key = kv.Key ?? "";
                    // 获取当前键对应的值节点
                    var v = kv.Value;
                    // 判断值节点是否为基础值类型（字符串、数字、布尔等可直接转换为字符串的节点）
                    if (v is System.Text.Json.Nodes.JsonValue val)
                    {
                        // 将值节点转换为字符串
                        var s = val.ToString();
                        // 尝试从结果字典中获取当前键对应的列表，不存在则创建新列表
                        if (!result.TryGetValue(key, out var list))
                        {
                            // 初始化新的字符串列表
                            list = new List<string?>();
                            // 将新列表存入结果字典的当前键下
                            result[key] = list;
                        }
                        // 将当前值添加到列表中
                        list.Add(s);
                    }
                    else
                    {
                        // 如果值节点不是基础值（是对象或数组），将其压入栈后续处理
                        stack.Push(v);
                    }
                }
            }
            // 判断当前节点是否为JSON数组类型
            else if (n is System.Text.Json.Nodes.JsonArray arr)
            {
                // 遍历数组中的所有元素
                foreach (var item in arr)
                {
                    // 将数组元素压入栈，后续处理每个元素
                    stack.Push(item);
                }
            }
        }

        // 返回遍历完成的聚合结果字典
        return result;
    }

    /// <summary>
    /// 判断输入的字符串是否代表缺失的字段值
    /// </summary>
    /// <param name="s">要检查的字符串值</param>
    /// <returns>如果是缺失值返回true，否则返回false</returns>
    private static bool IsMissingValue(string? s)
    {
        // 如果字符串为空或仅含空白字符，判定为缺失
        if (string.IsNullOrWhiteSpace(s))
            return true;
        // 如果字符串去除首尾空白后等于"<>"标记，判定为缺失（系统约定的缺失标记）
        return string.Equals(s.Trim(), "<>", StringComparison.Ordinal);
    }
}

/// <summary>
/// JSON元素属性读取的静态工具类，提供安全的类型化属性读取方法
/// </summary>
public static class JsonHelper
{
    /// <summary>
    /// 从JsonElement中安全获取字符串类型的属性值，处理不存在、空值和空白字符
    /// </summary>
    /// <param name="element">要读取属性的父JSON元素</param>
    /// <param name="propertyName">要读取的属性名称</param>
    /// <returns>处理后的属性字符串，不存在或无效时返回空字符串</returns>
    public static string GetJsonProperty(JsonElement element, string propertyName)
    {
        // 先尝试获取指定属性，存在则处理字符串空值并去除首尾空白，不存在直接返回空字符串
        return element.TryGetProperty(propertyName, out var value) ? (value.GetString() ?? "").Trim() : "";
    }

    /// <summary>
    /// 从JsonElement中安全获取布尔类型的属性值，严格校验值类型有效性
    /// </summary>
    /// <param name="element">要读取属性的父JSON元素</param>
    /// <param name="propertyName">要读取的属性名称</param>
    /// <returns>属性存在且为有效布尔值时返回实际值，否则返回false</returns>
    public static bool GetBooleanProperty(JsonElement element, string propertyName)
    {
        // 分三步校验：1.属性是否存在 2.属性值是否为合法布尔类型（仅true/false）3.返回布尔值本身，任意条件不满足则返回false
        return element.TryGetProperty(propertyName, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False && value.GetBoolean();
    }
}

/// <summary>
/// 工作流整体配置类，存储工作流的核心属性、步骤列表和校验规则
/// </summary>
public class WorkflowConfig
{
    /// <summary>
    /// 工作流唯一标识ID，用于区分不同的工作流模板
    /// </summary>
    public string WorkflowId { get; set; } = string.Empty;
    /// <summary>
    /// 工作流自身的版本号，用于迭代更新时的版本追踪
    /// </summary>
    public string WorkflowVersion { get; set; } = string.Empty;
    /// <summary>
    /// 配置结构的 schema 版本，默认从1开始，用于兼容不同格式的配置文件
    /// </summary>
    public int SchemaVersion { get; set; } = 1;
    /// <summary>
    /// 是否启用按年份维度的数据控制，开启后支持按年度存储和管理字段数据
    /// </summary>
    public bool YearControlEnabled { get; set; }
    /// <summary>
    /// 工作流对应的模板名称，用于前端展示和模板识别
    /// </summary>
    public string TemplateName { get; set; } = string.Empty;
    /// <summary>
    /// 模板的详细描述文本，说明该工作流的用途、适用场景等信息
    /// </summary>
    public string TemplateDescription { get; set; } = string.Empty;
    /// <summary>
    /// 工作流启动时的初始提示文本，作为流程开始的引导话术
    /// </summary>
    public string InitialPrompt { get; set; } = string.Empty;
    /// <summary>
    /// 工作流全部步骤完成后的结束提示文本，用于流程收尾的提示信息
    /// </summary>
    public string CompletionPrompt { get; set; } = string.Empty;
    /// <summary>
    /// 工作流包含的所有步骤列表，按流程执行顺序存储
    /// </summary>
    public List<WorkflowStep> Steps { get; set; } = new();
    /// <summary>
    /// 全局字段校验规则字典，键为字段名称，值为对应的校验规则描述，使用大小写敏感的字符串比较
    /// </summary>
    public Dictionary<string, string> ValidationRules { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// 工作流单个步骤的配置类，存储步骤的序号、参数、提示文本和字段定义等信息
/// </summary>
public class WorkflowStep
{
    /// <summary>
    /// 步骤的序号，用于自定义步骤的显示顺序，若未设置则默认按索引排序
    /// </summary>
    public int Step { get; set; }
    /// <summary>
    /// 当前步骤需要收集的参数名称，用于前端步骤标题的展示
    /// </summary>
    public string ParameterName { get; set; } = string.Empty;
    /// <summary>
    /// 当前步骤的提示文本，引导用户填写该步骤所需的信息
    /// </summary>
    public string PromptText { get; set; } = string.Empty;
    /// <summary>
    /// 该步骤对应的计算条目名称，用于关联后端的计算逻辑模块
    /// </summary>
    public string CorrespondingCalcItem { get; set; } = string.Empty;
    /// <summary>
    /// 是否启用可选参数的提示功能，开启后会提示用户填写非必填的可选参数
    /// </summary>
    public bool OptionalPromptEnabled { get; set; }
    /// <summary>
    /// 当前步骤必须填写的必填参数字段列表，所有字段都填写后才能进入下一步
    /// </summary>
    public List<string> RequiredParameters { get; set; } = new();
    /// <summary>
    /// 当前步骤支持填写的可选参数字段列表，用户可以选择是否填写
    /// </summary>
    public List<string> OptionalParameters { get; set; } = new();
    /// <summary>
    /// 当前步骤包含的所有表单字段定义列表，每个字段包含类型、校验规则等属性
    /// </summary>
    public List<WorkflowFieldDefinition> Fields { get; set; } = new();
}

/// <summary>
/// 工作流表单字段的定义类，存储字段的名称、类型、校验规则和绑定目标等属性，密封类防止被继承
/// </summary>
public sealed class WorkflowFieldDefinition
{
    /// <summary>
    /// 字段的显示名称，也是字段的唯一标识，用于前后端的数据绑定
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// 字段的数据类型，默认是字符串类型，支持number、bool等其他类型
    /// </summary>
    public string Type { get; set; } = "string";
    /// <summary>
    /// 关联的全局校验规则键，用于匹配ValidationRules中的校验规则，无规则则为null
    /// </summary>
    public string? RuleKey { get; set; }
    /// <summary>
    /// 该字段是否按年份维度存储数据，开启后会按年度拆分存储字段值
    /// </summary>
    public bool PerYear { get; set; }
    /// <summary>
    /// 该字段支持的年份范围字符串，仅对按年存储的字段有效，未设置则为null
    /// </summary>
    public string? YearRange { get; set; }
    /// <summary>
    /// 该字段绑定的目标列表，支持绑定到项目信息、年度参数等不同的存储位置
    /// </summary>
    public List<WorkflowFieldTarget> Targets { get; set; } = new();
}

/// <summary>
/// 字段绑定目标的定义类，存储目标的类型和绑定的键、分区等信息，密封类防止被继承
/// </summary>
public sealed class WorkflowFieldTarget
{
    /// <summary>
    /// 绑定目标的类型标识，支持projectInfo（项目信息）、byYearParam（年度参数）等类型
    /// </summary>
    public string Kind { get; set; } = string.Empty;
    /// <summary>
    /// 绑定的键名称，主要用于projectInfo类型的目标，指定绑定到项目信息的哪个字段
    /// </summary>
    public string? Key { get; set; }
    /// <summary>
    /// 绑定的分区名称，用于byYearParam类型的目标，指定年度参数的所属分区
    /// </summary>
    public string? Section { get; set; }
    /// <summary>
    /// 绑定的条目名称，用于byYearParam类型的目标，指定年度参数下的具体条目
    /// </summary>
    public string? Item { get; set; }
    /// <summary>
    /// 绑定的参数名称，用于byYearParam类型的目标，指定条目下的具体参数
    /// </summary>
    public string? Param { get; set; }
}