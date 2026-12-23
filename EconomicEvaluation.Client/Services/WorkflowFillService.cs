using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using EconomicEvaluation.Client.Models;

namespace EconomicEvaluation.Client.Services;

// 工作流参数填充服务类，负责处理工作流步骤中的参数保存、验证和同步
public class WorkflowFillService
{
    // 项目文档对象，存储整个项目的所有数据和配置
    private readonly ProjectDocument _projectDocument;
    // 参数验证服务，用于对输入参数进行规则校验
    private readonly ParameterValidationService _validationService;

    // 构造函数，通过依赖注入初始化项目文档和参数验证服务
    public WorkflowFillService(ProjectDocument projectDocument, ParameterValidationService validationService)
    {
        _projectDocument = projectDocument;
        _validationService = validationService;
    }

    // 重载的参数保存方法，当不需要指定字段映射目标时调用，默认传入null
    public SaveResult SaveParameters(int stepIndex, List<ParameterItemViewModel> parameters)
    {
        return SaveParameters(stepIndex, parameters, null);
    }

    // 核心参数保存方法，处理参数验证、存储到步骤节点、应用字段映射并同步到项目结果
    public SaveResult SaveParameters(int stepIndex, List<ParameterItemViewModel> parameters, List<FieldTargetMapping>? targets)
    {
        try
        {
            // 存储参数校验过程中发现的错误，key为参数名称，value为错误信息
            var errors = new Dictionary<string, string>();

            // 遍历所有输入的参数，先进行校验逻辑处理
            foreach (var param in parameters)
            {
                // 仅对存在验证规则的参数执行校验
                if (_validationService.HasRule(param.Name))
                {
                    // 初始化待校验的参数值，根据不同数据类型提取对应的值
                    string? valueToValidate = null;
                    
                    // 如果是表格类型参数，且表格存在行数据，提取第一行第一个值作为校验值
                    if (param.DataType == ParameterDataType.Table && param.TableRows != null && param.TableRows.Any())
                    {
                        valueToValidate = param.TableRows.First().Values.FirstOrDefault();
                    }
                    // 如果是年度类型参数，且年度值集合非空，提取第一个年度的数值作为校验值
                    else if (param.DataType == ParameterDataType.Yearly && param.YearlyValues != null && param.YearlyValues.Any())
                    {
                        valueToValidate = param.YearlyValues.Values.FirstOrDefault();
                    }
                    // 其他类型（简单类型）参数，直接取输入值作为校验值
                    else
                    {
                        valueToValidate = param.InputValue;
                    }

                    // 调用验证服务执行参数校验，空值转换为空字符串避免空引用
                    var result = _validationService.Validate(param.Name, valueToValidate ?? "");
                    // 如果校验不通过，将错误信息加入错误字典
                    if (!result.IsValid)
                    {
                        errors[param.Name] = result.ErrorMessage ?? "校验失败";
                    }
                }
            }

            // 如果存在任何校验错误，返回失败结果并携带错误信息
            if (errors.Count > 0)
                return SaveResult.Failed(errors);

            // 生成当前步骤的唯一标识键，步骤索引从0开始，因此+1生成step_1、step_2等格式的键
            var stepKey = $"step_{stepIndex + 1}";
            // 获取或创建项目文档中的所有工作流步骤集合
            var steps = GetOrCreateSteps();
            // 获取或创建当前步骤对应的节点对象，确保步骤节点存在
            var step = GetOrCreateStep(steps, stepKey);
            // 从步骤节点中提取values存储对象，如果不存在则初始化一个新的JsonObject
            var values = step["values"] as JsonObject ?? new JsonObject();

            // 再次遍历所有参数，将参数值序列化存储到values对象中
            foreach (var param in parameters)
            {
                // 根据参数的数据类型执行不同的序列化逻辑
                switch (param.DataType)
                {
                    // 简单类型参数，直接将输入值存储到values中
                    case ParameterDataType.Simple:
                        values[param.Name] = param.InputValue;
                        break;

                    // 年度类型参数，将年度键值对序列化为JsonObject存储
                    case ParameterDataType.Yearly:
                        if (param.YearlyValues != null)
                        {
                            var yearlyObj = new JsonObject();
                            // 遍历所有年度的数值，逐个存入年度对象
                            foreach (var kvp in param.YearlyValues)
                                yearlyObj[kvp.Key] = kvp.Value;
                            // 将年度对象存入values集合
                            values[param.Name] = yearlyObj;
                        }
                        break;

                    // 表格类型参数，将表格行数据序列化为JsonArray存储
                    case ParameterDataType.Table:
                        if (param.TableRows != null)
                        {
                            var tableArray = new JsonArray();
                            // 遍历表格的每一行数据
                            foreach (var row in param.TableRows)
            {
                var rowObj = new JsonObject();
                // 遍历行内的每个键值对，存入行对象
                foreach (var kvp in row)
                {
                    rowObj[kvp.Key] = kvp.Value;
                }
                // 将行对象添加到表格数组中
                tableArray.Add(rowObj);
            }
                            // 将表格数组存入values集合
                            values[param.Name] = tableArray;
                        }
                        break;
                }

                // 如果传入了字段映射目标列表，应用映射规则将参数值同步到指定位置
                if (targets != null)
                {
                    ApplyTargetMapping(param, targets);
                }
            }

            // 将更新后的values集合写回步骤节点
            step["values"] = values;
            // 更新步骤的最后修改时间，格式为yyyy-MM-dd HH:mm:ss
            step["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            // 同步工作流数据到填充节点.result和项目结果
            SyncWorkflowDataToProject();

            // 所有处理完成，返回成功结果
            return SaveResult.Success();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"SaveParameters exception: {ex.GetType().Name} - {ex.Message}\n{ex.StackTrace}");
            throw;
        }
    }

    private void SyncValuesToProjectResult(JsonObject values)
    {
        foreach (var kvp in values)
        {
            var key = kvp.Key;
            var value = kvp.Value;

            if (value is JsonObject valueObj)
            {
                if (IsYearlyData(valueObj))
                {
                    SyncYearlyDataToProjectResultDirect(key, valueObj);
                    SyncYearlyDataToFillNodeResult(key, valueObj);
                }
                else if (IsTableData(valueObj))
                {
                    SyncTableDataToProjectResultDirect(key, valueObj);
                    SyncTableDataToFillNodeResult(key, valueObj);
                }
            }
            else if (value is JsonArray tableArray)
            {
                SyncTableArrayDataToProjectResultDirect(key, tableArray);
                SyncTableArrayDataToFillNodeResult(key, tableArray);
            }
            else
            {
                SyncSimpleValueToProjectResultDirect(key, value?.ToString() ?? "");
                SyncSimpleValueToFillNodeResult(key, value?.ToString() ?? "");
            }
        }
    }

    private void SyncYearlyDataToProjectResultDirect(string key, JsonObject yearlyData)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    SyncYearlyDataToProjectResult(section, key, yearlyData);
                }
            }
        }
    }

    private void SyncTableDataToProjectResultDirect(string key, JsonObject tableData)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    SyncTableDataToProjectResult(section, key, tableData);
                }
            }
        }
    }

    private void SyncTableArrayDataToProjectResultDirect(string key, JsonArray tableArray)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    var tableData = new JsonObject();
                    var rowsArray = new JsonArray();
                    
                    foreach (var row in tableArray)
                    {
                        if (row is JsonObject rowObj)
                        {
                            rowsArray.Add(rowObj);
                        }
                    }
                    
                    tableData["rows"] = rowsArray;
                    SyncTableDataToProjectResult(section, key, tableData);
                }
            }
        }
    }

    private void SyncSimpleValueToProjectResultDirect(string key, string value)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    SyncSimpleValueToProjectResult(key, value);
                }
            }
        }
    }

    private void SyncYearlyDataToFillNodeResult(string key, JsonObject yearlyData)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    SyncYearlyDataToFillNode(section, key, yearlyData);
                }
            }
        }
    }

    private void SyncTableDataToFillNodeResult(string key, JsonObject tableData)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    SyncTableDataToFillNode(section, key, tableData);
                }
            }
        }
    }

    private void SyncTableArrayDataToFillNodeResult(string key, JsonArray tableArray)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    var tableData = new JsonObject();
                    var rowsArray = new JsonArray();

                    foreach (var row in tableArray)
                    {
                        if (row is JsonObject rowObj)
                        {
                            rowsArray.Add(rowObj);
                        }
                    }

                    tableData["rows"] = rowsArray;
                    SyncTableDataToFillNode(section, key, tableData);
                }
            }
        }
    }

    private void SyncSimpleValueToFillNodeResult(string key, string value)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    SyncSimpleValueToFillNode(key, value);
                }
            }
        }
    }



    private void SyncYearlyDataToFillNode(string section, string itemName, JsonObject yearlyData)
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        var fillNode = info["填充节点"] as JsonObject;
        if (fillNode == null)
        {
            fillNode = new JsonObject();
            info["填充节点"] = fillNode;
        }

        if (fillNode["result"] is not JsonObject fillNodeResult)
        {
            fillNodeResult = new JsonObject();
            fillNode["result"] = fillNodeResult;
        }

        if (fillNodeResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            fillNodeResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        var resultData = new JsonObject();
        foreach (var yearKvp in yearlyData)
        {
            var yearObj = new JsonObject();
            yearObj["值"] = yearKvp.Value;
            resultData[yearKvp.Key] = yearObj;
        }

        itemObj["参数"] = resultData;
    }

    private void SyncTableDataToFillNode(string section, string itemName, JsonObject tableData)
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        var fillNode = info["填充节点"] as JsonObject;
        if (fillNode == null)
        {
            fillNode = new JsonObject();
            info["填充节点"] = fillNode;
        }

        if (fillNode["result"] is not JsonObject fillNodeResult)
        {
            fillNodeResult = new JsonObject();
            fillNode["result"] = fillNodeResult;
        }

        if (fillNodeResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            fillNodeResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        itemObj["表格数据"] = tableData.DeepClone();
    }

    private void SyncSimpleValueToFillNode(string key, string value)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    var info = _projectDocument.Root["项目信息"] as JsonObject;
                    if (info == null)
                    {
                        info = new JsonObject();
                        _projectDocument.Root["项目信息"] = info;
                    }

                    var fillNode = info["填充节点"] as JsonObject;
                    if (fillNode == null)
                    {
                        fillNode = new JsonObject();
                        info["填充节点"] = fillNode;
                    }

                    if (fillNode["result"] is not JsonObject fillNodeResult)
                    {
                        fillNodeResult = new JsonObject();
                        fillNode["result"] = fillNodeResult;
                    }

                    if (fillNodeResult[section] is not JsonObject resultSection)
                    {
                        resultSection = new JsonObject();
                        fillNodeResult[section] = resultSection;
                    }

                    if (resultSection[key] is not JsonObject resultItem)
                    {
                        resultItem = new JsonObject();
                        resultSection[key] = resultItem;
                    }

                    var years = GetAvailableYears();
                    var resultData = new JsonObject();
                    foreach (var year in years)
                    {
                        var yearObj = new JsonObject();
                        yearObj["值"] = value;
                        resultData[year] = yearObj;
                    }
                    resultItem["参数"] = resultData;
                }
            }
        }
    }

    private void ApplyTargetMapping(ParameterItemViewModel param, List<FieldTargetMapping> targets)
        {
            foreach (var target in targets.Where(t => string.Equals(t.FieldName, param.Name, StringComparison.OrdinalIgnoreCase)))
            {
                switch (target.TargetKind)
                {
                    case "projectInfo":
                        ApplyProjectInfoMapping(target, param);
                        break;

                    case "byYearParam":
                        ApplyByYearParamMapping(target, param);
                        break;

                    case "sectionItem":
                        ApplySectionItemMapping(target, param);
                        break;
                }
            }
        }

    private void ApplyProjectInfoMapping(FieldTargetMapping target, ParameterItemViewModel param)
    {
        if (string.IsNullOrEmpty(target.TargetKey))
            return;

        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        info[target.TargetKey] = param.InputValue;
    }

    // 应用按年度参数映射的方法，将参数值映射到项目结果和填充节点的年度结构中
    private void ApplyByYearParamMapping(FieldTargetMapping target, ParameterItemViewModel param)
    {
        // 检查目标映射的Section、Item、Param是否都非空，任一为空则直接返回不处理
        if (string.IsNullOrEmpty(target.Section) || string.IsNullOrEmpty(target.Item) || string.IsNullOrEmpty(target.Param))
            return;

        // 准备年度数据用于同步到项目结果和填充节点
        JsonObject yearlyData = null;
        
        // 判断参数数据类型是否为年度类型，且年度值集合不为空
        if (param.DataType == ParameterDataType.Yearly && param.YearlyValues != null)
        {
            // 初始化年度数据对象
            yearlyData = new JsonObject();
            // 遍历参数中的年度键值对
            foreach (var yearKvp in param.YearlyValues)
            {
                yearlyData[yearKvp.Key] = yearKvp.Value;
            }
        }
        else
        {
            // 非年度类型参数，使用可用年份列表初始化年度数据
            yearlyData = new JsonObject();
            // 遍历所有可用年份
            foreach (var yearKey in GetAvailableYears())
            {
                yearlyData[yearKey] = param.InputValue;
            }
        }

        // 调用同步方法，将年度数据同步到项目结果和填充节点
        SyncYearlyDataByMapping(target.Section, target.Item, target.Param, yearlyData);
    }

    // 应用按section和item映射的方法，将参数值映射到项目结果和填充节点
    private void ApplySectionItemMapping(FieldTargetMapping target, ParameterItemViewModel param)
    {
        if (string.IsNullOrEmpty(target.Section) || string.IsNullOrEmpty(target.Item))
            return;

        var paramName = target.TargetKey ?? param.Name;

        if (param.DataType == ParameterDataType.Yearly && param.YearlyValues != null)
        {
            var yearlyObj = new JsonObject();
            foreach (var kvp in param.YearlyValues)
                yearlyObj[kvp.Key] = kvp.Value;
            SyncYearlyDataByMapping(target.Section, target.Item, paramName, yearlyObj);
        }
        else if (param.DataType == ParameterDataType.Table && param.TableRows != null)
        {
            var tableArray = new JsonArray();
            foreach (var row in param.TableRows)
            {
                var rowObj = new JsonObject();
                foreach (var kvp in row)
                {
                    rowObj[kvp.Key] = kvp.Value;
                }
                tableArray.Add(rowObj);
            }
            SyncTableDataByMapping(target.Section, target.Item, paramName, tableArray);
        }
        else
        {
            SyncSimpleValueByMapping(target.Section, target.Item, paramName, param.InputValue);
        }
    }

    private List<string> GetAvailableYears()
    {
        var years = new HashSet<string>();

        if (_projectDocument.Root["项目信息"] is JsonObject info)
        {
            if (int.TryParse(info["项目起始时间"]?.ToString(), out int startYear) &&
                int.TryParse(info["项目计算期"]?.ToString(), out int duration))
            {
                for (int i = 0; i < duration; i++)
                {
                    years.Add((startYear + i).ToString());
                }
            }
        }

        if (years.Count == 0)
        {
            years.Add(DateTime.Now.Year.ToString());
        }

        return years.ToList();
    }

    public void SyncWorkflowDataToProject()
    {
        var steps = GetSteps();
        if (steps == null)
            return;

        var workflowConfig = GetWorkflowConfig();
        if (workflowConfig == null)
            return;

        foreach (var stepEntry in steps)
        {
            if (stepEntry.Value is JsonObject step && step["values"] is JsonObject values)
            {
                var stepIndex = int.Parse(stepEntry.Key.Replace("step_", "")) + 1;
                SyncValuesToProjectWithMapping(values, workflowConfig, stepIndex);
            }
        }
    }

    private JsonObject? GetWorkflowConfig()
    {
        var chatWorkflow = _projectDocument.Root["chat提示工作流"] as JsonObject;
        if (chatWorkflow == null)
            return null;

        var paramCollectionFlow = chatWorkflow["参数收集流程"] as JsonArray;
        if (paramCollectionFlow == null)
            return null;

        var configObj = new JsonObject();
        for (int i = 0; i < paramCollectionFlow.Count; i++)
        {
            if (paramCollectionFlow[i] is JsonObject stepObj)
            {
                var stepNum = i + 1;
                configObj[$"step_{stepNum}"] = stepObj;
            }
        }
        return configObj;
    }

    private void SyncValuesToProjectWithMapping(JsonObject values, JsonObject workflowConfig, int stepIndex)
        {
            var stepKey = $"step_{stepIndex}";
            if (workflowConfig[stepKey] is not JsonObject stepConfig)
                return;

            var fieldDefinitions = stepConfig["字段定义"] as JsonArray;
            if (fieldDefinitions == null)
                return;

            foreach (var fieldDef in fieldDefinitions)
            {
                if (fieldDef is not JsonObject fieldObj)
                    continue;

                var fieldName = fieldObj["名称"]?.ToString();
                if (string.IsNullOrEmpty(fieldName))
                    continue;

                if (!values.ContainsKey(fieldName))
                    continue;

                var fieldValue = values[fieldName];

                List<JsonObject> targets = new List<JsonObject>();
                var targetField = fieldObj["目标"];
                if (targetField is JsonArray targetArray)
                {
                    foreach (var t in targetArray)
                    {
                        if (t is JsonObject targetObj)
                        {
                            targets.Add(targetObj);
                        }
                    }
                }
                else if (targetField is JsonObject targetObj)
                {
                    targets.Add(targetObj);
                }

                foreach (var target in targets)
                {
                    var targetKind = target["kind"]?.ToString();
                    var section = target["section"]?.ToString();
                    var item = target["item"]?.ToString();
                    var param = target["param"]?.ToString();
                    var targetKey = target["key"]?.ToString();

                    if (string.Equals(targetKind, "byYearParam", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(section) && !string.IsNullOrEmpty(item) && !string.IsNullOrEmpty(param))
                    {
                        if (fieldValue is JsonObject yearlyObj)
                        {
                            SyncYearlyDataByMapping(section, item, param, yearlyObj);
                        }
                        else
                        {
                            var yearlyData = new JsonObject();
                            foreach (var yearKey in GetAvailableYears())
                            {
                                yearlyData[yearKey] = fieldValue?.ToString() ?? "";
                            }
                            SyncYearlyDataByMapping(section, item, param, yearlyData);
                        }
                    }
                    else if (string.Equals(targetKind, "sectionItem", StringComparison.OrdinalIgnoreCase) &&
                             !string.IsNullOrEmpty(section) && !string.IsNullOrEmpty(item))
                    {
                        var paramName = targetKey ?? fieldName;
                        if (fieldValue is JsonObject yearlyObj)
                        {
                            SyncYearlyDataByMapping(section, item, paramName, yearlyObj);
                        }
                        else if (fieldValue is JsonArray tableArray)
                        {
                            SyncTableDataByMapping(section, item, paramName, tableArray);
                        }
                        else
                        {
                            SyncSimpleValueByMapping(section, item, paramName, fieldValue?.ToString() ?? "");
                        }
                    }
                    else if (string.Equals(targetKind, "projectInfo", StringComparison.OrdinalIgnoreCase))
                    {
                        var infoKey = targetKey ?? fieldName;
                        var info = _projectDocument.Root["项目信息"] as JsonObject;
                        if (info != null)
                        {
                            info[infoKey] = fieldValue?.ToString() ?? "";
                        }
                    }
                }
            }
        }

    private void SyncValuesToProject(JsonObject values)
    {
        foreach (var kvp in values)
        {
            var key = kvp.Key;
            var value = kvp.Value;

            if (value is JsonObject valueObj)
            {
                if (IsYearlyData(valueObj))
                {
                    SyncYearlyData(key, valueObj);
                }
                else if (IsTableData(valueObj))
                {
                    SyncTableData(key, valueObj);
                }
            }
            else if (value is JsonArray tableArray)
            {
                SyncTableArrayData(key, tableArray);
            }
            else
            {
                SyncSimpleValue(key, value?.ToString() ?? "");
            }
        }
    }

    private bool IsYearlyData(JsonObject obj)
    {
        foreach (var kvp in obj)
        {
            if (int.TryParse(kvp.Key, out _))
                return true;
        }
        return false;
    }

    private bool IsTableData(JsonObject obj)
    {
        return obj.ContainsKey("rows") || obj.ContainsKey("columns");
    }

    private void SyncYearlyData(string key, JsonObject yearlyData)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    SyncYearlyDataToProjectResult(section, key, yearlyData);
                }
            }
        }
    }

    private void SyncYearlyDataToProjectResult(string section, string itemName, JsonObject yearlyData)
    {
        if (_projectDocument.Root["项目结果"] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            _projectDocument.Root["项目结果"] = projectResult;
        }

        if (projectResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            projectResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        var resultData = new JsonObject();
        foreach (var yearKvp in yearlyData)
        {
            var yearObj = new JsonObject();
            yearObj["值"] = yearKvp.Value;
            resultData[yearKvp.Key] = yearObj;
        }

        itemObj["参数"] = resultData;
    }

    private void SyncYearlyDataByMapping(string section, string itemName, string paramName, JsonObject yearlyData)
    {
        SyncYearlyDataToProjectResultByMapping(section, itemName, paramName, yearlyData);
        SyncYearlyDataToFillNodeByMapping(section, itemName, paramName, yearlyData);
    }

    private void SyncYearlyDataToProjectResultByMapping(string section, string itemName, string paramName, JsonObject yearlyData)
    {
        if (_projectDocument.Root["项目结果"] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            _projectDocument.Root["项目结果"] = projectResult;
        }

        if (projectResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            projectResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        if (itemObj["参数"] is not JsonObject paramObj)
        {
            paramObj = new JsonObject();
            itemObj["参数"] = paramObj;
        }

        foreach (var yearKvp in yearlyData)
        {
            if (paramObj[yearKvp.Key] is not JsonObject yearObj)
            {
                yearObj = new JsonObject();
                paramObj[yearKvp.Key] = yearObj;
            }
            
            var value = yearKvp.Value;
            if (value != null)
            {
                var jsonString = System.Text.Json.JsonSerializer.Serialize(value, new System.Text.Json.JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                var clonedValue = JsonNode.Parse(jsonString);
                yearObj[paramName] = clonedValue;
            }
        }
    }

    private void SyncYearlyDataToFillNodeByMapping(string section, string itemName, string paramName, JsonObject yearlyData)
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        var fillNode = info["填充节点"] as JsonObject;
        if (fillNode == null)
        {
            fillNode = new JsonObject();
            info["填充节点"] = fillNode;
        }

        if (fillNode["result"] is not JsonObject fillNodeResult)
        {
            fillNodeResult = new JsonObject();
            fillNode["result"] = fillNodeResult;
        }

        if (fillNodeResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            fillNodeResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        if (itemObj["参数"] is not JsonObject paramObj)
        {
            paramObj = new JsonObject();
            itemObj["参数"] = paramObj;
        }

        foreach (var yearKvp in yearlyData)
        {
            if (paramObj[yearKvp.Key] is not JsonObject yearObj)
            {
                yearObj = new JsonObject();
                paramObj[yearKvp.Key] = yearObj;
            }
            
            var value = yearKvp.Value;
            if (value != null)
            {
                var jsonString = System.Text.Json.JsonSerializer.Serialize(value, new System.Text.Json.JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                var clonedValue = JsonNode.Parse(jsonString);
                yearObj[paramName] = clonedValue;
            }
        }
    }

    private void SyncSimpleValueByMapping(string section, string itemName, string paramName, string value)
    {
        SyncSimpleValueToProjectResultByMapping(section, itemName, paramName, value);
        SyncSimpleValueToFillNodeByMapping(section, itemName, paramName, value);
    }

    private void SyncSimpleValueToProjectResultByMapping(string section, string itemName, string paramName, string value)
    {
        if (_projectDocument.Root["项目结果"] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            _projectDocument.Root["项目结果"] = projectResult;
        }

        if (projectResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            projectResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        if (itemObj["参数"] is not JsonObject paramObj)
        {
            paramObj = new JsonObject();
            itemObj["参数"] = paramObj;
        }

        foreach (var yearKey in GetAvailableYears())
        {
            if (paramObj[yearKey] is not JsonObject yearObj)
            {
                yearObj = new JsonObject();
                paramObj[yearKey] = yearObj;
            }
            yearObj[paramName] = value;
        }
    }

    private void SyncSimpleValueToFillNodeByMapping(string section, string itemName, string paramName, string value)
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        var fillNode = info["填充节点"] as JsonObject;
        if (fillNode == null)
        {
            fillNode = new JsonObject();
            info["填充节点"] = fillNode;
        }

        if (fillNode["result"] is not JsonObject fillNodeResult)
        {
            fillNodeResult = new JsonObject();
            fillNode["result"] = fillNodeResult;
        }

        if (fillNodeResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            fillNodeResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        if (itemObj["参数"] is not JsonObject paramObj)
        {
            paramObj = new JsonObject();
            itemObj["参数"] = paramObj;
        }

        foreach (var yearKey in GetAvailableYears())
        {
            if (paramObj[yearKey] is not JsonObject yearObj)
            {
                yearObj = new JsonObject();
                paramObj[yearKey] = yearObj;
            }
            yearObj[paramName] = value;
        }
    }

    private void SyncTableDataByMapping(string section, string itemName, string paramName, JsonArray tableArray)
    {
        SyncTableDataToProjectResultByMapping(section, itemName, paramName, tableArray);
        SyncTableDataToFillNodeByMapping(section, itemName, paramName, tableArray);
    }

    private void SyncTableDataToProjectResultByMapping(string section, string itemName, string paramName, JsonArray tableArray)
    {
        if (_projectDocument.Root["项目结果"] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            _projectDocument.Root["项目结果"] = projectResult;
        }

        if (projectResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            projectResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        if (itemObj["参数"] is not JsonObject paramObj)
        {
            paramObj = new JsonObject();
            itemObj["参数"] = paramObj;
        }

        var tableData = new JsonObject();
        tableData["rows"] = tableArray.DeepClone();
        paramObj[paramName] = tableData;
    }

    private void SyncTableDataToFillNodeByMapping(string section, string itemName, string paramName, JsonArray tableArray)
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        var fillNode = info["填充节点"] as JsonObject;
        if (fillNode == null)
        {
            fillNode = new JsonObject();
            info["填充节点"] = fillNode;
        }

        if (fillNode["result"] is not JsonObject fillNodeResult)
        {
            fillNodeResult = new JsonObject();
            fillNode["result"] = fillNodeResult;
        }

        if (fillNodeResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            fillNodeResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        if (itemObj["参数"] is not JsonObject paramObj)
        {
            paramObj = new JsonObject();
            itemObj["参数"] = paramObj;
        }

        var tableData = new JsonObject();
        tableData["rows"] = tableArray.DeepClone();
        paramObj[paramName] = tableData;
    }

    private void SyncTableData(string key, JsonObject tableData)
    {
    }

    private void SyncTableArrayData(string key, JsonArray tableArray)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject)
                {
                    var tableData = new JsonObject();
                    var rowsArray = new JsonArray();
                    
                    foreach (var row in tableArray)
                    {
                        if (row is JsonObject rowObj)
                        {
                            rowsArray.Add(rowObj);
                        }
                    }
                    
                    tableData["rows"] = rowsArray;

                    SyncTableDataToProjectResult(section, key, tableData);
                }
            }
        }
    }

    private void SyncTableDataToProjectResult(string section, string itemName, JsonObject tableData)
    {
        if (_projectDocument.Root["项目结果"] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            _projectDocument.Root["项目结果"] = projectResult;
        }

        if (projectResult[section] is not JsonObject resultSection)
        {
            resultSection = new JsonObject();
            projectResult[section] = resultSection;
        }

        if (resultSection[itemName] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            resultSection[itemName] = itemObj;
        }

        itemObj["表格数据"] = tableData.DeepClone();
    }

    private void SyncSimpleValue(string key, string value)
    {
        if (_projectDocument.Root["项目信息"] is JsonObject info)
        {
            if (info.ContainsKey(key))
            {
                info[key] = value;
            }
        }

        SyncSimpleValueToProjectResult(key, value);
    }

    private void SyncSimpleValueToProjectResult(string key, string value)
    {
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            if (_projectDocument.Root[section] is JsonObject sectionObj)
            {
                if (sectionObj[key] is JsonObject itemObj)
                {
                    if (_projectDocument.Root["项目结果"] is not JsonObject projectResult)
                    {
                        projectResult = new JsonObject();
                        _projectDocument.Root["项目结果"] = projectResult;
                    }

                    if (projectResult[section] is not JsonObject resultSection)
                    {
                        resultSection = new JsonObject();
                        projectResult[section] = resultSection;
                    }

                    if (resultSection[key] is not JsonObject resultItem)
                    {
                        resultItem = new JsonObject();
                        resultSection[key] = resultItem;
                    }

                    var years = GetAvailableYears();
                    var resultData = new JsonObject();
                    foreach (var year in years)
                    {
                        var yearObj = new JsonObject();
                        yearObj["值"] = value;
                        resultData[year] = yearObj;
                    }
                    resultItem["参数"] = resultData;
                }
            }
        }
    }

    public Dictionary<string, object> GetFilledParameters()
    {
        var result = new Dictionary<string, object>();
        var steps = GetSteps();

        if (steps == null)
            return result;

        foreach (var step in steps)
        {
            if (step.Value is JsonObject stepObj && stepObj["values"] is JsonObject values)
            {
                foreach (var kvp in values)
                    result[kvp.Key] = kvp.Value ?? "";
            }
        }

        return result;
    }

    public bool HasStepData(int stepIndex)
    {
        var stepKey = $"step_{stepIndex + 1}";
        var steps = GetSteps();

        if (steps == null || !steps.ContainsKey(stepKey))
            return false;

        if (steps[stepKey] is JsonObject stepObj && stepObj["values"] is JsonObject values)
            return values.Count > 0;

        return false;
    }

    public JsonObject? GetStepData(int stepIndex)
    {
        var stepKey = $"step_{stepIndex + 1}";
        var steps = GetSteps();

        if (steps == null || !steps.ContainsKey(stepKey))
            return null;

        return steps[stepKey] as JsonObject;
    }

    public void ClearStepData(int stepIndex)
    {
        var stepKey = $"step_{stepIndex + 1}";
        var steps = GetSteps();

        if (steps != null && steps.ContainsKey(stepKey))
        {
            steps.Remove(stepKey);
        }
    }

    public void InitializeSteps()
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        var fillNode = info["填充节点"] as JsonObject;
        if (fillNode == null)
        {
            fillNode = new JsonObject
            {
                ["schemaVersion"] = 2,
                ["steps"] = new JsonObject()
            };
            info["填充节点"] = fillNode;
        }
        else
        {
            if (fillNode["steps"] is not JsonObject)
                fillNode["steps"] = new JsonObject();
        }
    }

    public void ClearAllSteps()
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
            return;

        var fillNode = info["填充节点"] as JsonObject;
        if (fillNode != null)
        {
            fillNode["steps"] = new JsonObject();
        }
    }

    private JsonObject GetOrCreateSteps()
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        var fillNode = info["填充节点"] as JsonObject;

        if (fillNode == null)
        {
            fillNode = new JsonObject
            {
                ["schemaVersion"] = 2,
                ["steps"] = new JsonObject()
            };
            info["填充节点"] = fillNode;
        }

        if (fillNode["steps"] is not JsonObject steps)
        {
            steps = new JsonObject();
            fillNode["steps"] = steps;
        }

        return steps;
    }

    private JsonObject GetOrCreateStep(JsonObject steps, string stepKey)
    {
        if (steps[stepKey] is JsonObject step)
            return step;

        step = new JsonObject
        {
            ["title"] = "",
            ["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ["values"] = new JsonObject()
        };
        steps[stepKey] = step;

        return step;
    }

    private JsonObject? GetSteps()
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        var fillNode = info?["填充节点"] as JsonObject;

        return fillNode?["steps"] as JsonObject;
    }
}

public class SaveResult
{
    public bool IsSuccess { get; }
    public Dictionary<string, string>? Errors { get; }

    public SaveResult(bool isSuccess, Dictionary<string, string>? errors)
    {
        IsSuccess = isSuccess;
        Errors = errors;
    }

    public static SaveResult Success() => new(true, null);
    public static SaveResult Failed(Dictionary<string, string> errors) => new(false, errors);
}

public enum ParameterDataType
{
    Simple,
    Yearly,
    Table
}

public class ParameterItemViewModel
{
    public string Name { get; set; } = "";
    public string InputValue { get; set; } = "";
    public ParameterDataType DataType { get; set; } = ParameterDataType.Simple;
    public Dictionary<string, string>? YearlyValues { get; set; }
    public List<Dictionary<string, string>>? TableRows { get; set; }
}

public class FieldTargetMapping
{
    public string FieldName { get; set; } = "";
    public string TargetKind { get; set; } = "";
    public string? TargetKey { get; set; }
    public string? Section { get; set; }
    public string? Item { get; set; }
    public string? Param { get; set; }
}
