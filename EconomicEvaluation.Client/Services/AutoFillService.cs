using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Models;
using EconomicEvaluation.Client.Services.Logging;
using EconomicEvaluation.Client.ViewModels;
using System.Diagnostics;

namespace EconomicEvaluation.Client.Services;

public class AutoFillService
{
    // 项目文档实例，存储项目的所有配置和数据
    private readonly ProjectDocument _projectDocument;
    // 工作流填充服务实例，用于处理工作流中的参数填充逻辑
    private readonly WorkflowFillService _workflowFillService;
    // 预留的 overhead token 数量，用于处理大模型请求的额外开销
    private const int OverheadTokens = 2000;
    
    // 进度更新事件，外部可以订阅该事件获取自动填充的进度信息
    public event Action<string>? OnProgressUpdate;
    
    // 构造函数，通过依赖注入初始化所有依赖项
    public AutoFillService(ProjectDocument projectDocument, WorkflowFillService workflowFillService)
    {
        _projectDocument = projectDocument;
        _workflowFillService = workflowFillService;
    }

    // 带参数验证的自动填充执行方法，接收一个调用大模型的委托作为参数
    public async Task<AutoFillResult> ExecuteWithValidationAsync(Func<string, Task<string>> sendToLLM)
        => await ExecuteWithValidationAsync(sendToLLM, includeExistingAutoFillValues: true);

    public async Task<AutoFillResult> ExecuteWithValidationAsync(
        Func<string, Task<string>> sendToLLM,
        bool includeExistingAutoFillValues)
    {
        // 整体捕获所有异常，统一处理返回失败结果
        try
        {
            // 更新进度：开始获取工作流数据
            UpdateProgress("正在获取工作流数据...");
            // 收集工作流中已有的数据
            var workflowData = CollectWorkflowData();
            
            // 更新进度：开始获取原始节点数据
            UpdateProgress("正在获取原始节点数据...");
            // 收集所有节点的原始数据（未填充的模板数据）
            var originalData = CollectOriginalData(includeExistingAutoFillValues);
            
            // 更新进度：开始检测已填充的参数
            UpdateProgress("正在检测已填充参数...");
            // 验证并识别所有已填充和未填充的参数，返回验证结果
            var validationResult = ValidateFilledParameters(workflowData, originalData);
            
            // 如果没有未填充的参数，直接完成流程
            if (validationResult.UnfilledParameters.Count == 0)
            {
                // 更新进度：所有参数已填充，无需调用大模型
                UpdateProgress("所有参数已填充完成，无需调用大模型");
                // 将验证出的已填充参数应用到项目中
                ApplyResultsFromValidation(validationResult);
                // 返回成功结果，空的结果字典
                return AutoFillResult.Success(new Dictionary<string, object>());
            }
            
            // 更新进度：开始合并数据并替换已填参数
            UpdateProgress("正在合并数据并替换已填参数...");
            // 合并工作流数据和原始数据，替换掉所有已经填充的参数
            var mergedData = MergeDataWithValidation(workflowData, originalData, validationResult);
            
            // 更新进度：开始构建提示词
            UpdateProgress("正在构建提示词...");
            // 构建发送给大模型的基础提示词，包含所有上下文信息
            var basePrompt = BuildBasePrompt(workflowData, mergedData, validationResult);
            // 估算基础提示词的token数量，用于后续分块判断
            var baseTokens = TokenEstimator.EstimateTokens(basePrompt);
            
            // 输出调试日志：基础提示词构建完成，记录token数量
            
            // 验证基础提示词的大小是否符合大模型的输入限制
            ValidatePromptSize(baseTokens);
            
            // 更新进度：开始生成子节点分块
            UpdateProgress("正在生成子节点分块...");
            // 将需要填充的参数按节点分块，避免单个请求超过大模型的token限制
            var chunks = CreateChildNodeChunks(basePrompt, baseTokens, mergedData, validationResult);
            
            // 计算所有分块的总token数量
            var totalChunkTokens = chunks.Sum(c => c.Tokens);
            // 输出调试日志：分块生成完成，记录分块数量和总token数
            
            // 验证所有分块的大小是否都符合限制
            ValidateChunks(chunks);
            
            // 更新进度：开始生成提示词文件
            UpdateProgress("正在生成Prompt文件...");
            // 生成包含所有分块的提示词文件，用于存档或检查
            var promptFileResult = GeneratePromptFile(workflowData, mergedData, validationResult, chunks);
            
            // 将基础提示词和所有分块内容保存到本地文件
            SavePromptToLocal(basePrompt, chunks);
            
            // 存储所有大模型返回的填充结果
            var allResults = new Dictionary<string, object>();
            // 创建执行日志，记录整个自动填充过程的所有信息
            var executionLog = CreateExecutionLog(basePrompt, chunks);
            // 记录已处理完成的分块数量
            int processedChunks = 0;
            
            // 遍历所有分块，逐个提交给大模型处理
            foreach (var chunk in chunks)
            {
                // 创建分块信息对象，记录该分块的所有处理过程数据
                var chunkInfo = new ChunkInfo
                {
                    ChunkIndex = chunk.Index,
                    Years = chunk.Years.ToList(),
                    Tokens = chunk.Tokens,
                    PromptContent = chunk.Content
                };
                // 将分块信息添加到执行日志中
                executionLog.Chunks.Add(chunkInfo);
                
                // 捕获单个分块处理过程中的异常，记录到日志后继续抛出
                try
                {
                    // 检查分块内容中是否包含需要填充的标记"<>"
                    if (!ContainsFillMarker(chunk.Content))
                    {
                        // 输出调试日志：该分块没有需要填充的参数，跳过提交大模型
                        // 记录跳过原因到分块信息
                        chunkInfo.LlmResponse = "跳过：无需要填写的参数";
                        // 解析结果设为空字典
                        chunkInfo.ParsedResult = new Dictionary<string, object>();
                        ClientLogger.Info(
                            "llm.autofill.skipped",
                            data: new JsonObject
                            {
                                ["chunkIndex"] = chunk.Index,
                                ["tokens"] = chunk.Tokens,
                                ["section"] = chunk.Section ?? "",
                                ["item"] = chunk.Item ?? ""
                            },
                            category: "llm",
                            traceId: executionLog.ExecutionId,
                            username: UserSession.Username,
                            projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
                        // 已处理分块数加一
                        processedChunks++;
                        // 跳过当前分块，继续处理下一个
                        continue;
                    }
                    
                    // 获取当前分块所属的模块和项目名称，用于进度显示
                    var section = chunk.Section ?? "";
                    var item = chunk.Item ?? "";
                    // 更新进度：显示当前正在处理的分块信息
                    UpdateProgress($"正在处理: {section}/{item} ({processedChunks + 1}/{chunks.Count})");
                    
                    // 输出调试日志：提交当前分块给大模型，记录分块的token数量
                    
                    // 调用传入的大模型请求委托，发送分块内容并获取返回结果
                    var sw = Stopwatch.StartNew();
                    ClientLogger.Info(
                        "llm.autofill.request",
                        data: new JsonObject
                        {
                            ["chunkIndex"] = chunk.Index,
                            ["tokens"] = chunk.Tokens,
                            ["section"] = section,
                            ["item"] = item,
                            ["prompt"] = chunk.Content
                        },
                        category: "llm",
                        traceId: executionLog.ExecutionId,
                        username: UserSession.Username,
                        projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
                    var response = await sendToLLM(chunk.Content);
                    sw.Stop();
                    // 将大模型的返回结果记录到分块信息中
                    chunkInfo.LlmResponse = response;

                    ClientLogger.Info(
                        "llm.autofill.response",
                        data: new JsonObject
                        {
                            ["chunkIndex"] = chunk.Index,
                            ["section"] = section,
                            ["item"] = item,
                            ["llmResponse"] = response ?? "",
                            ["length"] = response?.Length ?? 0,
                            ["elapsedMs"] = sw.ElapsedMilliseconds
                        },
                        category: "llm",
                        traceId: executionLog.ExecutionId,
                        username: UserSession.Username,
                        projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));

                    // 如果大模型返回空内容，抛出自定义的自动填充异常
                    if (string.IsNullOrWhiteSpace(response))
                        throw new AutoFillException($"大模型返回空内容（{section}/{item}）");
                    
                    // 解析大模型返回的JSON格式结果，转换为字典对象
                    var results = ParseResponse(response);
                    // 对解析出的结果进行规范化处理，确保格式统一
                    var normalizedResults = NormalizeChunkResults(chunk, results);
                    // 如果规范化后的结果为空，抛出异常说明解析失败
                    if (normalizedResults.Count == 0)
                        throw new AutoFillException($"大模型返回的JSON为空或无法解析（{section}/{item}）");

                    // 将当前分块的结果合并到全局结果字典中
                    MergeTopLevelResults(allResults, normalizedResults);
                    // 将规范化后的结果记录到分块信息中
                    chunkInfo.ParsedResult = normalizedResults;
                    // 已处理分块数加一
                    processedChunks++;
                }
                catch (Exception ex)
                {
                    // 将异常信息记录到分块信息中
                    chunkInfo.ErrorMessage = ex.Message;
                    ClientLogger.Error(
                        "llm.autofill.error",
                        ex,
                        message: ex.Message,
                        data: new JsonObject
                        {
                            ["chunkIndex"] = chunk.Index,
                            ["tokens"] = chunk.Tokens,
                            ["section"] = chunk.Section ?? "",
                            ["item"] = chunk.Item ?? "",
                            ["prompt"] = chunk.Content
                        },
                        category: "llm",
                        traceId: executionLog.ExecutionId,
                        username: UserSession.Username,
                        projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
                    // 重新抛出异常，终止整个流程
                    throw;
                }
            }
            
            // 更新进度：开始将所有结果写入项目
            UpdateProgress("正在写入结果...");
            // 将所有大模型返回的填充结果应用到项目文档中
            ApplyResults(allResults);
            
            // 将最终的全局结果记录到执行日志
            executionLog.FinalResult = allResults;
            // 标记执行日志的状态为成功
            executionLog.Status = "Success";
            // 将执行日志保存到本地文件
            SaveExecutionLog(executionLog);
            
            // 更新进度：自动填充全部完成
            UpdateProgress("自动填充完成");
            // 返回成功结果，包含所有填充的参数
            return AutoFillResult.Success(allResults);
        }
        // 捕获自定义的自动填充异常，返回失败结果并携带错误信息
        catch (AutoFillException ex)
        {
            return AutoFillResult.Failed(ex.Message);
        }
        // 捕获所有其他未预期的异常，同样返回失败结果
        catch (Exception ex)
        {
            return AutoFillResult.Failed(ex.Message);
        }
    }
    
    
    public async Task<AutoFillResult> ExecuteAsync(Func<string, Task<string>> sendToLLM)
        => await ExecuteAsync(sendToLLM, includeExistingAutoFillValues: true);

    public async Task<AutoFillResult> ExecuteAsync(Func<string, Task<string>> sendToLLM, bool includeExistingAutoFillValues)
    {
        try
        {
            UpdateProgress("正在获取工作流数据...");
            var workflowData = CollectWorkflowData();
            
            UpdateProgress("正在获取原始节点数据...");
            var originalData = CollectOriginalData(includeExistingAutoFillValues);
            
            var mergedData = MergeData(workflowData, originalData);
            
            UpdateProgress("正在构建提示词...");
            var basePrompt = BuildBasePrompt(workflowData, mergedData);
            var baseTokens = TokenEstimator.EstimateTokens(basePrompt);
            
            
            ValidatePromptSize(baseTokens);
            
            UpdateProgress("正在生成子节点分块...");
            var chunks = CreateChildNodeChunks(basePrompt, baseTokens, mergedData);
            
            var totalChunkTokens = chunks.Sum(c => c.Tokens);
            
            ValidateChunks(chunks);
            
            SavePromptToLocal(basePrompt, chunks);
            
            var allResults = new Dictionary<string, object>();
            var executionLog = CreateExecutionLog(basePrompt, chunks);
            int processedChunks = 0;
            
            foreach (var chunk in chunks)
            {
                var chunkInfo = new ChunkInfo
                {
                    ChunkIndex = chunk.Index,
                    Years = chunk.Years.ToList(),
                    Tokens = chunk.Tokens,
                    PromptContent = chunk.Content
                };
                executionLog.Chunks.Add(chunkInfo);
                
                try
                {
                    if (!ContainsFillMarker(chunk.Content))
                    {
                        chunkInfo.LlmResponse = "跳过：无需要填写的参数";
                        chunkInfo.ParsedResult = new Dictionary<string, object>();
                        ClientLogger.Info(
                            "llm.autofill.skipped",
                            data: new JsonObject
                            {
                                ["chunkIndex"] = chunk.Index,
                                ["tokens"] = chunk.Tokens,
                                ["section"] = chunk.Section ?? "",
                                ["item"] = chunk.Item ?? ""
                            },
                            category: "llm",
                            traceId: executionLog.ExecutionId,
                            username: UserSession.Username,
                            projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
                        processedChunks++;
                        continue;
                    }
                    
                    var section = chunk.Section ?? "";
                    var item = chunk.Item ?? "";
                    UpdateProgress($"正在处理: {section}/{item} ({processedChunks + 1}/{chunks.Count})");
                    
                    
                    var sw = Stopwatch.StartNew();
                    ClientLogger.Info(
                        "llm.autofill.request",
                        data: new JsonObject
                        {
                            ["chunkIndex"] = chunk.Index,
                            ["tokens"] = chunk.Tokens,
                            ["section"] = section,
                            ["item"] = item,
                            ["prompt"] = chunk.Content
                        },
                        category: "llm",
                        traceId: executionLog.ExecutionId,
                        username: UserSession.Username,
                        projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
                    var response = await sendToLLM(chunk.Content);
                    sw.Stop();
                    chunkInfo.LlmResponse = response;

                    ClientLogger.Info(
                        "llm.autofill.response",
                        data: new JsonObject
                        {
                            ["chunkIndex"] = chunk.Index,
                            ["section"] = section,
                            ["item"] = item,
                            ["llmResponse"] = response ?? "",
                            ["length"] = response?.Length ?? 0,
                            ["elapsedMs"] = sw.ElapsedMilliseconds
                        },
                        category: "llm",
                        traceId: executionLog.ExecutionId,
                        username: UserSession.Username,
                        projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));

                    if (string.IsNullOrWhiteSpace(response))
                        throw new AutoFillException($"大模型返回空内容（{section}/{item}）");
                    
                    var results = ParseResponse(response);
                    var normalizedResults = NormalizeChunkResults(chunk, results);
                    if (normalizedResults.Count == 0)
                        throw new AutoFillException($"大模型返回的JSON为空或无法解析（{section}/{item}）");

                    MergeTopLevelResults(allResults, normalizedResults);
                    chunkInfo.ParsedResult = normalizedResults;
                    processedChunks++;
                }
                catch (Exception ex)
                {
                    chunkInfo.ErrorMessage = ex.Message;
                    ClientLogger.Error(
                        "llm.autofill.error",
                        ex,
                        message: ex.Message,
                        data: new JsonObject
                        {
                            ["chunkIndex"] = chunk.Index,
                            ["tokens"] = chunk.Tokens,
                            ["section"] = chunk.Section ?? "",
                            ["item"] = chunk.Item ?? "",
                            ["prompt"] = chunk.Content
                        },
                        category: "llm",
                        traceId: executionLog.ExecutionId,
                        username: UserSession.Username,
                        projectKey: RuntimeOutputPaths.GetProjectKey(_projectDocument));
                    throw;
                }
            }
            
            UpdateProgress("正在写入结果...");
            ApplyResults(allResults);
            
            executionLog.FinalResult = allResults;
            executionLog.Status = "Success";
            SaveExecutionLog(executionLog);
            
            UpdateProgress("自动填充完成");
            return AutoFillResult.Success(allResults);
        }
        catch (AutoFillException ex)
        {
            return AutoFillResult.Failed(ex.Message);
        }
        catch (Exception ex)
        {
            return AutoFillResult.Failed(ex.Message);
        }
    }
    
    private void UpdateProgress(string message)
    {
        OnProgressUpdate?.Invoke(message);
    }
    
    private Dictionary<string, object> MergeData(Dictionary<string, object> workflowData, Dictionary<string, object> originalData)
    {
        var merged = new Dictionary<string, object>();
        
        foreach (var section in new[] { "投资成本", "费用", "效益" })
        {
            if (!originalData.TryGetValue(section, out var sectionObj) || sectionObj is not Dictionary<string, object> sectionData)
                continue;
            
            var mergedSection = new Dictionary<string, object>(sectionData);
            
            foreach (var key in sectionData.Keys.ToList())
            {
                if (workflowData.TryGetValue(key, out var workflowValue))
                {
                    mergedSection[key] = workflowValue;
                }
            }
            
            merged[section] = mergedSection;
        }
        
        return merged;
    }

    public ParameterValidationResult ValidateFilledParameters(Dictionary<string, object> workflowData, Dictionary<string, object> originalData)
    {
        var result = new ParameterValidationResult();
        
        var fieldMappings = GetFieldMappingsFromWorkflow();
        
        foreach (var section in new[] { "投资成本", "费用", "效益" })
        {
            if (!originalData.TryGetValue(section, out var sectionObj) || sectionObj is not Dictionary<string, object> sectionData)
                continue;

            foreach (var itemEntry in sectionData)
            {
                var itemName = itemEntry.Key;
                if (itemName == "prompt") continue;

                var itemData = itemEntry.Value;
                var filledParams = new List<ParameterMatch>();
                var unfilledParams = new List<string>();

                if (itemData is JsonObject jsonObj)
                {
                    ProcessItemData(workflowData, section, itemName, jsonObj, filledParams, unfilledParams, fieldMappings);
                }
                else if (itemData is Dictionary<string, object> dict)
                {
                    ProcessItemDataDictionary(workflowData, section, itemName, dict, filledParams, unfilledParams, fieldMappings);
                }

                result.FilledParameters.AddRange(filledParams);
                result.UnfilledParameters.AddRange(unfilledParams);
            }
        }

        return result;
    }

    private List<FieldMapping> GetFieldMappingsFromWorkflow()
    {
        var mappings = new List<FieldMapping>();
        
        var workflowConfig = _projectDocument.Root["chat提示工作流"] as JsonObject;
        if (workflowConfig == null)
            return mappings;

        var paramCollectionFlow = workflowConfig["参数收集流程"] as JsonArray;
        if (paramCollectionFlow == null)
            return mappings;

        foreach (var stepObj in paramCollectionFlow)
        {
            if (stepObj is not JsonObject step)
                continue;

            var fieldDefinitions = step["字段定义"] as JsonArray;
            if (fieldDefinitions == null)
                continue;

            foreach (var fieldDef in fieldDefinitions)
            {
                if (fieldDef is not JsonObject field)
                    continue;

                var fieldName = field["名称"]?.ToString();
                if (string.IsNullOrEmpty(fieldName))
                    continue;

                var target = field["目标"];
                if (target is JsonObject targetObj)
                {
                    var targetKind = targetObj["kind"]?.ToString();
                    var section = targetObj["section"]?.ToString();
                    var item = targetObj["item"]?.ToString();
                    var param = targetObj["param"]?.ToString();

                    if (string.Equals(targetKind, "byYearParam", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(section) && !string.IsNullOrEmpty(item) && !string.IsNullOrEmpty(param))
                    {
                        mappings.Add(new FieldMapping
                        {
                            WorkflowFieldName = fieldName,
                            Section = section,
                            Item = item,
                            Param = param
                        });
                    }
                }
                else if (target is JsonArray targetArray)
                {
                    foreach (var t in targetArray)
                    {
                        if (t is JsonArray targetArrayItem)
                        {
                            foreach (var arrayItem in targetArrayItem)
                            {
                                if (arrayItem is JsonObject arrayTargetObj)
                                {
                                    var targetKind = arrayTargetObj["kind"]?.ToString();
                                    var section = arrayTargetObj["section"]?.ToString();
                                    var item = arrayTargetObj["item"]?.ToString();
                                    var param = arrayTargetObj["param"]?.ToString();

                                    if (string.Equals(targetKind, "byYearParam", StringComparison.OrdinalIgnoreCase) &&
                                        !string.IsNullOrEmpty(section) && !string.IsNullOrEmpty(item) && !string.IsNullOrEmpty(param))
                                    {
                                        mappings.Add(new FieldMapping
                                        {
                                            WorkflowFieldName = fieldName,
                                            Section = section,
                                            Item = item,
                                            Param = param
                                        });
                                    }
                                }
                            }
                        }
                        else if (t is JsonObject arrayTargetObj)
                        {
                            var targetKind = arrayTargetObj["kind"]?.ToString();
                            var section = arrayTargetObj["section"]?.ToString();
                            var item = arrayTargetObj["item"]?.ToString();
                            var param = arrayTargetObj["param"]?.ToString();

                            if (string.Equals(targetKind, "byYearParam", StringComparison.OrdinalIgnoreCase) &&
                                !string.IsNullOrEmpty(section) && !string.IsNullOrEmpty(item) && !string.IsNullOrEmpty(param))
                            {
                                mappings.Add(new FieldMapping
                                {
                                    WorkflowFieldName = fieldName,
                                    Section = section,
                                    Item = item,
                                    Param = param
                                });
                            }
                        }
                    }
                }
            }
        }

        return mappings;
    }

    private class FieldMapping
    {
        public string WorkflowFieldName { get; set; } = "";
        public string Section { get; set; } = "";
        public string Item { get; set; } = "";
        public string Param { get; set; } = "";
    }

    private void ProcessItemData(Dictionary<string, object> workflowData, string section, string itemName, JsonObject jsonObj, 
                                 List<ParameterMatch> filledParams, List<string> unfilledParams, 
                                 List<FieldMapping>? fieldMappings = null)
    {
        if (jsonObj.TryGetPropertyValue("参数", out var paramNode) && paramNode is JsonObject paramsObj)
        {
            foreach (var yearEntry in paramsObj)
            {
                var year = yearEntry.Key;
                if (yearEntry.Value is JsonObject yearObj)
                {
                    foreach (var paramEntry in yearObj)
                    {
                        var paramName = paramEntry.Key;
                        var paramValue = paramEntry.Value?.ToString() ?? "";

                        if (paramValue == "<>")
                        {
                            var matchedValue = FindMatchingWorkflowValue(workflowData, paramName, section, itemName, year, fieldMappings);
                            if (!string.IsNullOrEmpty(matchedValue))
                            {
                                filledParams.Add(new ParameterMatch
                                {
                                    Section = section,
                                    Item = itemName,
                                    Year = year,
                                    ParameterName = paramName,
                                    WorkflowValue = matchedValue,
                                    OriginalValue = paramValue
                                });
                            }
                            else
                            {
                                unfilledParams.Add($"{section}.{itemName}.{year}.{paramName}");
                            }
                        }
                        else
                        {
                            filledParams.Add(new ParameterMatch
                            {
                                Section = section,
                                Item = itemName,
                                Year = year,
                                ParameterName = paramName,
                                WorkflowValue = paramValue,
                                OriginalValue = paramValue,
                                AlreadyFilled = true
                            });
                        }
                    }
                }
            }
        }
    }

    private void ProcessItemDataDictionary(Dictionary<string, object> workflowData, string section, string itemName, 
                                           Dictionary<string, object> dict, List<ParameterMatch> filledParams, 
                                           List<string> unfilledParams, List<FieldMapping>? fieldMappings = null)
    {
        if (dict.TryGetValue("参数", out var paramObj) && paramObj is Dictionary<string, object> paramsDict)
        {
            foreach (var yearEntry in paramsDict)
            {
                var year = yearEntry.Key;
                if (yearEntry.Value is Dictionary<string, object> yearDict)
                {
                    foreach (var paramEntry in yearDict)
                    {
                        var paramName = paramEntry.Key;
                        var paramValue = paramEntry.Value?.ToString() ?? "";

                        if (paramValue == "<>")
                        {
                            var matchedValue = FindMatchingWorkflowValue(workflowData, paramName, section, itemName, year, fieldMappings);
                            if (!string.IsNullOrEmpty(matchedValue))
                            {
                                filledParams.Add(new ParameterMatch
                                {
                                    Section = section,
                                    Item = itemName,
                                    Year = year,
                                    ParameterName = paramName,
                                    WorkflowValue = matchedValue,
                                    OriginalValue = paramValue
                                });
                            }
                            else
                            {
                                unfilledParams.Add($"{section}.{itemName}.{year}.{paramName}");
                            }
                        }
                        else
                        {
                            filledParams.Add(new ParameterMatch
                            {
                                Section = section,
                                Item = itemName,
                                Year = year,
                                ParameterName = paramName,
                                WorkflowValue = paramValue,
                                OriginalValue = paramValue,
                                AlreadyFilled = true
                            });
                        }
                    }
                }
            }
        }
    }

    private string FindMatchingWorkflowValue(Dictionary<string, object> workflowData, string paramName, 
                                            string section, string itemName, string year, 
                                            List<FieldMapping>? fieldMappings = null)
    {
        if (fieldMappings != null)
        {
            var mapping = fieldMappings.FirstOrDefault(m => 
                string.Equals(m.Section, section, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(m.Item, itemName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(m.Param, paramName, StringComparison.OrdinalIgnoreCase));
            
            if (mapping != null && workflowData.TryGetValue(mapping.WorkflowFieldName, out var mappedValue))
            {
                return ExtractYearValue(mappedValue, year) ?? mappedValue.ToString() ?? "";
            }
        }

        var possibleKeys = new List<string>
        {
            paramName,
            $"{itemName}_{paramName}",
            $"{section}_{paramName}",
            $"{section}_{itemName}_{paramName}",
            $"{paramName}_{year}",
            $"{itemName}{paramName}",
            $"{section}{paramName}",
            $"{section}{itemName}{paramName}"
        };

        foreach (var key in possibleKeys)
        {
            if (workflowData.TryGetValue(key, out var value))
            {
                return ExtractYearValue(value, year) ?? value.ToString() ?? "";
            }
        }

        foreach (var kvp in workflowData)
        {
            var workflowKey = kvp.Key;
            if (workflowKey.Contains(paramName) || paramName.Contains(workflowKey))
            {
                return ExtractYearValue(kvp.Value, year) ?? kvp.Value.ToString() ?? "";
            }
        }

        return "";
    }

    private string? ExtractYearValue(object value, string year)
    {
        if (value is JsonObject jsonObj && jsonObj.ContainsKey(year))
        {
            return jsonObj[year]?.ToString();
        }
        else if (value is Dictionary<string, object> dict && dict.TryGetValue(year, out var yearValue))
        {
            return yearValue?.ToString();
        }
        return null;
    }

    private Dictionary<string, object> MergeDataWithValidation(Dictionary<string, object> workflowData, 
                                                               Dictionary<string, object> originalData,
                                                               ParameterValidationResult validationResult)
    {
        var merged = new Dictionary<string, object>();

        foreach (var section in new[] { "投资成本", "费用", "效益" })
        {
            if (!originalData.TryGetValue(section, out var sectionObj) || sectionObj is not Dictionary<string, object> sectionData)
                continue;

            var mergedSection = new Dictionary<string, object>();

            foreach (var itemEntry in sectionData)
            {
                var itemName = itemEntry.Key;
                if (itemName == "prompt")
                {
                    mergedSection[itemName] = itemEntry.Value;
                    continue;
                }

                var itemData = itemEntry.Value;
                var processedItem = ProcessItemWithValidation(itemData, section, itemName, validationResult);
                mergedSection[itemName] = processedItem;
            }

            merged[section] = mergedSection;
        }

        return merged;
    }

    private object ProcessItemWithValidation(object itemData, string section, string itemName, 
                                            ParameterValidationResult validationResult)
    {
        if (itemData is JsonObject jsonObj)
        {
            var result = new JsonObject();
            
            foreach (var kvp in jsonObj)
            {
                if (kvp.Key == "参数" && kvp.Value is JsonObject paramsObj)
                {
                    var processedParams = new JsonObject();
                    foreach (var yearEntry in paramsObj)
                    {
                        var year = yearEntry.Key;
                        if (yearEntry.Value is JsonObject yearObj)
                        {
                            var processedYear = new JsonObject();
                            foreach (var paramEntry in yearObj)
                            {
                                var paramName = paramEntry.Key;
                                var paramValue = paramEntry.Value?.ToString() ?? "";

                                if (paramValue == "<>")
                                {
                                    var match = validationResult.FilledParameters.FirstOrDefault(
                                        p => p.Section == section && p.Item == itemName && 
                                             p.Year == year && p.ParameterName == paramName);
                                    
                                    if (match != null && !string.IsNullOrEmpty(match.WorkflowValue))
                                    {
                                        processedYear[paramName] = match.WorkflowValue;
                                    }
                                    else
                                    {
                                        processedYear[paramName] = "<>";
                                    }
                                }
                                else
                                {
                                    processedYear[paramName] = paramValue;
                                }
                            }
                            processedParams[year] = processedYear;
                        }
                    }
                    result["参数"] = processedParams;
                }
                else
                {
                    result[kvp.Key] = kvp.Value;
                }
            }
            return result;
        }

        return itemData;
    }

    private string GeneratePromptFile(Dictionary<string, object> workflowData, Dictionary<string, object> mergedData,
                                      ParameterValidationResult validationResult, List<PromptChunk> chunks)
    {
        try
        {
            var promptsDir = RuntimeOutputPaths.GetPromptsTempDirectory(_projectDocument);


            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            
            var promptFileData = new
            {
                Timestamp = timestamp,
                ProjectName = GetProjectName(),
                ValidationSummary = new
                {
                    TotalParameters = validationResult.FilledParameters.Count + validationResult.UnfilledParameters.Count,
                    FilledCount = validationResult.FilledParameters.Count(p => !p.AlreadyFilled),
                    AlreadyFilledCount = validationResult.FilledParameters.Count(p => p.AlreadyFilled),
                    UnfilledCount = validationResult.UnfilledParameters.Count
                },
                FilledParameters = validationResult.FilledParameters.Select(p => new
                {
                    p.Section,
                    p.Item,
                    p.Year,
                    p.ParameterName,
                    p.WorkflowValue,
                    p.AlreadyFilled
                }).ToList(),
                UnfilledParameters = validationResult.UnfilledParameters,
                WorkflowData = workflowData,
                MergedData = mergedData,
                Chunks = chunks.Select(c => new
                {
                    c.Index,
                    c.Section,
                    c.Item,
                    c.Tokens,
                    c.Years,
                    c.IsLast
                }).ToList()
            };

            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            
            
            try
            {
                var json = JsonSerializer.Serialize(promptFileData, options);
                
                var filePath = Path.Combine(promptsDir, $"{timestamp}_prompt_with_validation.json");
                File.WriteAllText(filePath, json);

                return filePath;
            }
            catch (JsonException jsonEx)
            {
                throw;
            }
        }
        catch (Exception ex)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 验证基础提示词的Token数量是否符合模型的最大限制
    /// </summary>
    /// <param name="baseTokens">基础提示词估算出的Token总数</param>
    /// <exception cref="AutoFillException">当基础提示词Token数超过可用限制时抛出异常</exception>
    private void ValidatePromptSize(int baseTokens)
    {
        // 从Token估算器获取当前模型支持的最大Token数量
        var maxTokens = TokenEstimator.GetMaxTokens();
        // 计算可用的Token数量：总最大Token数减去预留的开销Token（用于系统提示、响应格式等额外消耗）
        var availableTokens = maxTokens - OverheadTokens;

        // 检查基础提示词的Token数是否超过了可用的Token限制
        if (baseTokens > availableTokens)
        {
            // 如果超过限制，抛出自定义的自动填充异常，携带当前Token数和可用Token数的详细错误信息
            throw new AutoFillException($"基础Prompt超过token限制。当前: {baseTokens}, 可用: {availableTokens}");
        }
    }

    /// <summary>
    /// 构建年份与对应数据片段的映射字典，将原始数据按年份拆分存储
    /// </summary>
    /// <param name="originalData">收集到的原始项目数据字典</param>
    /// <returns>年份为键，对应年份的序列化数据字符串为值的字典</returns>
    private Dictionary<string, string> BuildYearDataMap(Dictionary<string, object> originalData)
    {
        // 初始化年份数据映射字典，用于存储每个年份对应的序列化数据
        var yearDataMap = new Dictionary<string, string>();
        // 从原始数据中提取所有出现的年份集合
        var years = ExtractAllYears(originalData);

        // 遍历所有提取到的年份，为每个年份生成对应的数据片段
        foreach (var year in years)
        {
            // 提取当前年份的所有相关数据，并序列化为字符串
            var yearData = ExtractYearData(originalData, year);
            // 将年份和对应的数据存入映射字典
            yearDataMap[year] = yearData;
        }

        // 返回构建完成的年份数据映射
        return yearDataMap;
    }

    /// <summary>
    /// 基于年份数据将完整提示词拆分为多个符合token限制的分块，分批发送给LLM
    /// </summary>
    /// <param name="basePrompt">基础提示词内容，包含通用的任务要求和全局参数</param>
    /// <param name="baseTokens">基础提示词估算的token数量</param>
    /// <param name="yearDataMap">年份与对应数据片段的映射字典</param>
    /// <returns>拆分完成的提示词分块列表</returns>
    private List<PromptChunk> CreateYearBasedChunks(string basePrompt, int baseTokens, Dictionary<string, string> yearDataMap)
    {
        // 初始化分块列表，用于存储所有生成的提示词分块
        var chunks = new List<PromptChunk>();
        // 获取模型支持的最大token数量
        var maxTokens = TokenEstimator.GetMaxTokens();
        // 计算可用于存储年份数据的剩余token：总token - 基础提示词token - 预留开销token
        var availableTokens = maxTokens - baseTokens - OverheadTokens;

        // 处理没有任何年份数据的边界情况
        if (yearDataMap.Count == 0)
        {
            // 直接创建仅包含基础提示词的单个分块
            chunks.Add(new PromptChunk
            {
                Index = 0, // 分块索引，唯一标识该分块
                Content = basePrompt, // 分块内容仅为基础提示词
                Years = new List<string>(), // 无关联年份
                Tokens = baseTokens, // token数量等于基础提示词的token数
                IsLast = true // 标记为最后一个分块
            });
            // 返回仅包含一个分块的列表
            return chunks;
        }

        // 初始化当前分块要包含的年份列表
        var currentYears = new List<string>();
        // 初始化当前分块的内容字符串构建器，用于拼接年份数据
        var currentYearContent = new StringBuilder();
        // 初始化当前分块已使用的年份数据token总数
        var currentYearTokens = 0;
        // 初始化分块索引计数器，从0开始递增
        var chunkIndex = 0;

        // 将年份字典中的键按年份从小到大排序，确保分块中的年份顺序连续
        var sortedYears = yearDataMap.Keys.OrderBy(y => y).ToList();

        // 遍历所有排序后的年份，逐个添加到当前分块，直到超过token限制则创建新分块
        foreach (var year in sortedYears)
        {
            // 获取当前年份对应的序列化数据字符串
            var yearData = yearDataMap[year];
            // 估算当前年份数据的token数量
            var yearTokens = TokenEstimator.EstimateTokens(yearData);

            // 检查如果添加当前年份的数据，是否会超过剩余可用的token，且当前分块已有数据
            if (currentYearTokens + yearTokens > availableTokens && currentYears.Count > 0)
            {
                // 创建当前已积累的分块并添加到分块列表，标记为非最后一个分块
                chunks.Add(CreateChunk(chunkIndex++, basePrompt, currentYears, currentYearContent, baseTokens, currentYearTokens, false));

                // 重置当前分块的所有状态，准备创建新的分块
                currentYears.Clear(); // 清空年份列表
                currentYearContent.Clear(); // 清空内容构建器
                currentYearTokens = 0; // 重置token计数器
            }

            // 将当前年份添加到当前分块的年份列表中
            currentYears.Add(year);
            // 将当前年份的数据拼接到当前分块的内容中，添加年份标识分隔
            currentYearContent.Append($"\n[年份 {year} 数据]\n{yearData}");
            // 累加当前年份的token数量到当前分块的总token数
            currentYearTokens += yearTokens;
        }

        // 处理循环结束后剩余的未添加到分块的年份数据
        if (currentYears.Count > 0)
        {
            // 创建最后一个分块并添加到分块列表，标记为最后一个分块
            chunks.Add(CreateChunk(chunkIndex, basePrompt, currentYears, currentYearContent, baseTokens, currentYearTokens, true));
        }

        // 返回所有构建完成的提示词分块列表
        return chunks;
    }

    /// <summary>
    /// 辅助创建单个提示词分块的工厂方法，封装分块的初始化逻辑
    /// </summary>
    /// <param name="index">分块的唯一索引</param>
    /// <param name="basePrompt">基础提示词内容</param>
    /// <param name="years">当前分块包含的年份列表</param>
    /// <param name="contentBuilder">当前分块的年份数据内容构建器</param>
    /// <param name="baseTokens">基础提示词的token数量</param>
    /// <param name="yearTokens">当前分块所有年份数据的总token数量</param>
    /// <param name="isLast">是否为最后一个分块的标记</param>
    /// <returns>初始化完成的PromptChunk对象</returns>
    private PromptChunk CreateChunk(int index, string basePrompt, List<string> years, StringBuilder contentBuilder, 
                                     int baseTokens, int yearTokens, bool isLast)
    {
        // 创建并返回一个新的提示词分块对象，填充所有属性
        return new PromptChunk
        {
            Index = index, // 设置分块索引
            Content = basePrompt + contentBuilder.ToString(), // 拼接基础提示词和年份数据作为分块完整内容
            Years = new List<string>(years), // 复制年份列表，避免外部修改影响分块内部数据
            Tokens = baseTokens + yearTokens, // 计算分块的总token数：基础token加年份数据token
            IsLast = isLast // 设置是否为最后一个分块的标记
        };
    }

    /// <summary>
    /// 验证所有生成的提示词分块的有效性，确保分块数量和token数量符合要求
    /// </summary>
    /// <param name="chunks">生成的提示词分块列表</param>
    /// <exception cref="AutoFillException">当分块数量为0或任意分块token超过限制时抛出异常</exception>
    private void ValidateChunks(List<PromptChunk> chunks)
    {
        // 首先检查分块列表是否为空，确保至少生成了一个可处理的分块
        if (chunks.Count == 0)
        {
            // 如果没有生成任何分块，抛出业务异常终止流程
            throw new AutoFillException("未能生成任何分块");
        }

        // 获取当前模型支持的最大token总数，用于后续的分块大小校验
        var maxTokens = TokenEstimator.GetMaxTokens();
        // 遍历所有生成的分块，逐个校验每个分块的token数量
        foreach (var chunk in chunks)
        {
            // 检查当前分块的token总数是否超过了模型的最大限制
            if (chunk.Tokens > maxTokens)
            {
                // 如果超过限制，抛出异常并携带分块索引、当前token数和最大限制的详细信息
                throw new AutoFillException($"分块 {chunk.Index} 超过token限制: {chunk.Tokens} > {maxTokens}");
            }
        }
    }

    private List<PromptChunk> CreateChildNodeChunks(string basePrompt, int baseTokens, Dictionary<string, object> mergedData)
    {
        return CreateChildNodeChunks(basePrompt, baseTokens, mergedData, null);
    }

    private List<PromptChunk> CreateChildNodeChunks(string basePrompt, int baseTokens, Dictionary<string, object> mergedData, ParameterValidationResult? validationResult)
    {
        var chunks = new List<PromptChunk>();
        var maxTokens = TokenEstimator.GetMaxTokens();
        var availableTokens = maxTokens - OverheadTokens;
        var chunkIndex = 0;

        // 提取完整的指令部分（包含全局提示词、工作流参数、项目基本信息等）
        var (instruction, context) = SplitPromptIntoInstructionAndContext(basePrompt, baseTokens, maxTokens);
        var instructionTokens = TokenEstimator.EstimateTokens(instruction);
        
        // 如果完整的提示词在限制内，直接使用整个内容
        var maxAvailableTokens = maxTokens - OverheadTokens;
        
        if (baseTokens <= maxAvailableTokens)
        {
            chunks.Add(new PromptChunk
            {
                Index = 0,
                Content = basePrompt,
                Years = ExtractAllYears(mergedData).ToList(),
                Tokens = baseTokens,
                IsLast = true,
                Section = null,
                Item = null
            });
            return chunks;
        }

        // 如果需要分割，则按section/item方式分割，但每个分块都包含完整的instruction
        foreach (var section in new[] { "投资成本", "费用", "效益" })
        {
            if (!mergedData.TryGetValue(section, out var sectionObj) || sectionObj is not Dictionary<string, object> sectionData)
                continue;

            string sectionPrompt = "";
            if (sectionData.TryGetValue("prompt", out var promptObj))
            {
                if (promptObj is JsonNode jsonNode)
                    sectionPrompt = ConvertPromptToString(jsonNode);
                else
                    sectionPrompt = promptObj?.ToString() ?? "";
            }

            var sectionContentBuilder = new StringBuilder();
            sectionContentBuilder.Append($"\n【{section}】\n");
            
            if (!string.IsNullOrEmpty(sectionPrompt))
            {
                sectionContentBuilder.Append($"prompt: \"{sectionPrompt}\"\n");
            }

            var sectionItems = sectionData.Keys.Where(k => k != "prompt" && k != "合计").ToList();
            var sectionItemContents = new List<(string content, bool hasUnfilled, List<string> years)>();
            var itemsWithUnfilled = new List<string>();

            foreach (var item in sectionItems)
            {
                var itemData = sectionData[item];
                var filteredData = FilterUnfilledParameters(section, item, itemData, validationResult);
                var hasUnfilled = filteredData != null;
                
                if (hasUnfilled)
                {
                    var itemContentBuilder = new StringBuilder();
                    
                    string itemPromptStr = "";
                    if (itemData is JsonObject jsonObj && jsonObj.ContainsKey("prompt"))
                    {
                        itemPromptStr = ConvertPromptToString(jsonObj["prompt"]);
                    }
                    else if (itemData is Dictionary<string, object> dict && dict.TryGetValue("prompt", out var itemPrompt))
                    {
                        if (itemPrompt is JsonNode itemJsonNode)
                            itemPromptStr = ConvertPromptToString(itemJsonNode);
                        else
                            itemPromptStr = itemPrompt?.ToString() ?? "";
                    }
                    
                    if (!string.IsNullOrEmpty(itemPromptStr))
                    {
                        itemContentBuilder.Append($"item_prompt: \"{itemPromptStr}\"\n");
                    }
                    
                    var itemJson = SerializeJson(filteredData!);
                    itemContentBuilder.Append($"{item}: {itemJson}");
                    var years = ExtractYearsFromItemFiltered(itemData, validationResult, section, item);
                    sectionItemContents.Add((itemContentBuilder.ToString(), hasUnfilled, years));
                    itemsWithUnfilled.Add(item);
                }
            }

            // 如果没有任何待填充的项，跳过这个 section
            if (sectionItemContents.Count == 0)
                continue;

            var fullSectionContent = sectionContentBuilder.ToString() + string.Join("\n", sectionItemContents.Select(sic => sic.content));
            var fullSectionTokens = instructionTokens + TokenEstimator.EstimateTokens(fullSectionContent);

            if (fullSectionTokens <= availableTokens)
            {
                chunks.Add(new PromptChunk
                {
                    Index = chunkIndex++,
                    Content = instruction + fullSectionContent,
                    Years = ExtractYearsFromSectionFiltered(sectionData, validationResult, section),
                    Tokens = fullSectionTokens,
                    IsLast = false,
                    Section = section,
                    Item = null
                });
            }
            else
            {
                for (int i = 0; i < itemsWithUnfilled.Count; i++)
                {
                    var item = itemsWithUnfilled[i];
                    var (itemContent, _, years) = sectionItemContents[i];
                    
                    var itemChunkContentBuilder = new StringBuilder();
                    itemChunkContentBuilder.Append($"\n【{section} - {item}】\n");
                    
                    if (!string.IsNullOrEmpty(sectionPrompt))
                    {
                        itemChunkContentBuilder.Append($"prompt: \"{sectionPrompt}\"\n");
                    }
                    
                    itemChunkContentBuilder.Append(itemContent);
                    
                    var itemChunkContent = itemChunkContentBuilder.ToString();
                    var totalTokens = instructionTokens + TokenEstimator.EstimateTokens(itemChunkContent);

                    chunks.Add(new PromptChunk
                    {
                        Index = chunkIndex++,
                        Content = instruction + itemChunkContent,
                        Years = years,
                        Tokens = totalTokens,
                        IsLast = false,
                        Section = section,
                        Item = item
                    });
                }
            }
        }

        if (chunks.Count > 0)
            chunks.Last().IsLast = true;

        return chunks;
    }

    private List<string> ExtractYearsFromSection(Dictionary<string, object> sectionData)
    {
        var years = new HashSet<string>();
        foreach (var kvp in sectionData)
        {
            if (kvp.Key == "prompt")
                continue;
            ExtractYearsFromValue(kvp.Value, years);
        }
        return years.ToList();
    }

    private List<string> ExtractYearsFromSectionFiltered(Dictionary<string, object> sectionData, ParameterValidationResult? validationResult, string section)
    {
        var years = new HashSet<string>();
        foreach (var kvp in sectionData)
        {
            if (kvp.Key == "prompt")
                continue;
            ExtractYearsFromValueFiltered(kvp.Value, years, validationResult, section, kvp.Key);
        }
        return years.ToList();
    }

    private List<string> ExtractYearsFromItemFiltered(object itemData, ParameterValidationResult? validationResult, string section, string itemName)
    {
        var years = new HashSet<string>();
        ExtractYearsFromValueFiltered(itemData, years, validationResult, section, itemName);
        return years.ToList();
    }

    private void ExtractYearsFromValueFiltered(object? value, HashSet<string> years, ParameterValidationResult? validationResult, string section, string itemName)
    {
        if (validationResult == null)
        {
            ExtractYearsFromValue(value, years);
            return;
        }

        if (value is JsonObject jsonObj)
        {
            if (jsonObj.TryGetPropertyValue("参数", out var paramsNode) && paramsNode is JsonObject paramsObj)
            {
                foreach (var yearEntry in paramsObj)
                {
                    var year = yearEntry.Key;
                    if (yearEntry.Value is JsonObject yearObj)
                    {
                        foreach (var paramEntry in yearObj)
                        {
                            var paramName = paramEntry.Key;
                            var paramValue = paramEntry.Value?.ToString() ?? "";

                            if (paramValue == "<>")
                            {
                                var isUnfilled = !validationResult.FilledParameters.Any(
                                    p => p.Section == section && p.Item == itemName && 
                                         p.Year == year && p.ParameterName == paramName &&
                                         !string.IsNullOrEmpty(p.WorkflowValue));
                                
                                if (isUnfilled)
                                {
                                    years.Add(year);
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }
        else if (value is Dictionary<string, object> dict)
        {
            if (dict.TryGetValue("参数", out var paramsNode) && paramsNode is Dictionary<string, object> paramsDict)
            {
                foreach (var yearEntry in paramsDict)
                {
                    var year = yearEntry.Key;
                    if (yearEntry.Value is Dictionary<string, object> yearDict)
                    {
                        foreach (var paramEntry in yearDict)
                        {
                            var paramName = paramEntry.Key;
                            var paramValue = paramEntry.Value?.ToString() ?? "";

                            if (paramValue == "<>")
                            {
                                var isUnfilled = !validationResult.FilledParameters.Any(
                                    p => p.Section == section && p.Item == itemName && 
                                         p.Year == year && p.ParameterName == paramName &&
                                         !string.IsNullOrEmpty(p.WorkflowValue));
                                
                                if (isUnfilled)
                                {
                                    years.Add(year);
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private (string instruction, string context) SplitPromptIntoInstructionAndContext(string basePrompt, int baseTokens, int maxTokens)
    {
        // 始终提取干净的指令部分（到输出规则为止），避免后续重复添加内容
        var lines = basePrompt.Split('\n');
        var instruction = new List<string>();
        var context = new List<string>();
        bool inContext = false;

        foreach (var line in lines)
        {
            // 遇到【原节点参数及其计算说明】时开始进入context部分
            if (line.StartsWith("【原节点参数"))
            {
                inContext = true;
            }

            if (inContext)
                context.Add(line);
            else
                instruction.Add(line);
        }

        var instructionStr = string.Join("\n", instruction);
        var contextStr = string.Join("\n", context);

        return (instructionStr, contextStr);
    }

    private string TruncateContextToFit(string context, int maxTokens)
    {
        var lines = context.Split('\n');
        var result = new List<string>();
        var currentTokens = 0;

        foreach (var line in lines)
        {
            var lineTokens = TokenEstimator.EstimateTokens(line);
            if (currentTokens + lineTokens > maxTokens * 0.9) // 保留10%余量
            {
                break;
            }
            result.Add(line);
            currentTokens += lineTokens;
        }

        return string.Join("\n", result);
    }

    private List<string> ExtractYearsFromItem(object itemData)
    {
        var years = new List<string>();
        
        if (itemData is JsonObject jsonObj)
        {
            foreach (var kvp in jsonObj)
            {
                if (int.TryParse(kvp.Key, out _))
                    years.Add(kvp.Key);
            }
        }
        else if (itemData is Dictionary<string, object> dict)
        {
            foreach (var kvp in dict)
            {
                if (int.TryParse(kvp.Key, out _))
                    years.Add(kvp.Key);
            }
        }

        return years;
    }

    private void SavePromptToLocal(string basePrompt, List<PromptChunk> chunks)
    {
        try
        {
            var promptsDir = RuntimeOutputPaths.GetPromptsTempDirectory(_projectDocument);


            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var promptData = new
            {
                Timestamp = timestamp,
                BasePrompt = basePrompt,
                Chunks = chunks.Select(c => new
                {
                    c.Index,
                    c.Section,
                    c.Item,
                    c.Tokens,
                    c.Years
                }).ToList()
            };


            var options = new JsonSerializerOptions 
            { 
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            
            try
            {
                var json = JsonSerializer.Serialize(promptData, options);
                
                var filePath = Path.Combine(promptsDir, $"{timestamp}_prompt.json");
                File.WriteAllText(filePath, json);

                var latestPath = Path.Combine(promptsDir, "latest_prompt.json");
                File.WriteAllText(latestPath, json);
            }
            catch (JsonException jsonEx)
            {
                throw;
            }

            UpdateHistory(timestamp, chunks.Count);
        }
        catch (Exception ex)
        {
        }
    }
    
    private void UpdateHistory(string timestamp, int chunkCount)
    {
        try
        {
            var promptsDir = RuntimeOutputPaths.GetPromptsTempDirectory(_projectDocument);
            var historyPath = Path.Combine(promptsDir, "history.json");


            List<object> history;
            if (File.Exists(historyPath))
            {
                var existing = File.ReadAllText(historyPath);
                
                try
                {
                    history = JsonSerializer.Deserialize<List<object>>(existing) ?? new List<object>();
                }
                catch (JsonException jsonEx)
                {
                    history = new List<object>();
                }
            }
            else
            {
                history = new List<object>();
            }

            history.Add(new
            {
                Timestamp = timestamp,
                ChunkCount = chunkCount,
                ProjectName = GetProjectName()
            });

            if (history.Count > 50)
                history.RemoveAt(0);

            var json = JsonSerializer.Serialize(history, new JsonSerializerOptions 
            { 
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            File.WriteAllText(historyPath, json);
        }
        catch (Exception ex)
        {
        }
    }

    private PromptChunkLog CreateExecutionLog(string basePrompt, List<PromptChunk> chunks)
    {
        return new PromptChunkLog
        {
            ExecutionId = Guid.NewGuid().ToString(),
            ExecutionTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ProjectName = GetProjectName(),
            BasePrompt = basePrompt,
            TotalChunks = chunks.Count,
            Chunks = new List<ChunkInfo>(),
            Status = "Running"
        };
    }

    private void ApplyResults(Dictionary<string, object> results)
    {
        var normalized = UnwrapResultContainer(results);
        ApplyFilledParamsToFillSteps(normalized);
        _projectDocument.RecalculateAll();
        MergeLlmResultsToProjectResult(normalized);
        SyncProjectResultToInfoFillResult();
    }

    private void ApplyResultsFromValidation(ParameterValidationResult validationResult)
    {
        ApplyFilledParameters(validationResult.FilledParameters);
        _projectDocument.RecalculateAll();
        SyncProjectResultToInfoFillResult();
    }

    private static void MergeTopLevelResults(IDictionary<string, object> allResults, IDictionary<string, object> addResults)
    {
        foreach (var kvp in addResults)
        {
            if (!allResults.TryGetValue(kvp.Key, out var existing))
            {
                allResults[kvp.Key] = kvp.Value is JsonNode n ? CloneJsonNode(n)! : kvp.Value;
                continue;
            }

            if (existing is JsonObject existingObj && kvp.Value is JsonObject addObj)
            {
                DeepMergeJsonObject(existingObj, addObj);
                allResults[kvp.Key] = existingObj;
                continue;
            }

            allResults[kvp.Key] = kvp.Value is JsonNode n2 ? CloneJsonNode(n2)! : kvp.Value;
        }
    }

    private static void DeepMergeJsonObject(JsonObject target, JsonObject source)
    {
        foreach (var kvp in source)
        {
            if (kvp.Value is JsonObject srcObj && target[kvp.Key] is JsonObject dstObj)
            {
                DeepMergeJsonObject(dstObj, srcObj);
                continue;
            }

            target[kvp.Key] = CloneJsonNode(kvp.Value);
        }
    }

    private static void DeepMergeExistingJsonObject(JsonObject target, JsonObject source)
    {
        foreach (var kvp in source)
        {
            if (!target.ContainsKey(kvp.Key))
                continue;

            if (kvp.Value is JsonObject srcObj && target[kvp.Key] is JsonObject dstObj)
            {
                DeepMergeExistingJsonObject(dstObj, srcObj);
                continue;
            }

            target[kvp.Key] = CloneJsonNode(kvp.Value);
        }
    }

    private static Dictionary<string, object> NormalizeChunkResults(PromptChunk chunk, Dictionary<string, object> results)
    {
        if (results.Count == 0)
            return results;

        if (results.ContainsKey("投资成本") || results.ContainsKey("费用") || results.ContainsKey("效益"))
            return results;

        var section = (chunk.Section ?? "").Trim();
        if (string.IsNullOrWhiteSpace(section))
            return results;

        var item = (chunk.Item ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(item))
        {
            if (results.Count == 1 && results.TryGetValue(item, out var itemValue) && itemValue is JsonObject)
                return new Dictionary<string, object> { [section] = new JsonObject { [item] = CloneJsonNode((JsonNode)itemValue) } };

            var itemObj = new JsonObject();
            foreach (var kvp in results)
                itemObj[kvp.Key] = kvp.Value is JsonNode n ? CloneJsonNode(n) : JsonValue.Create(kvp.Value?.ToString() ?? "");

            return new Dictionary<string, object> { [section] = new JsonObject { [item] = itemObj } };
        }

        var sectionObj = new JsonObject();
        foreach (var kvp in results)
            sectionObj[kvp.Key] = kvp.Value is JsonNode n ? CloneJsonNode(n) : JsonValue.Create(kvp.Value?.ToString() ?? "");

        return new Dictionary<string, object> { [section] = sectionObj };
    }

    private void ApplyFilledParamsToFillSteps(Dictionary<string, object> results)
    {
        if (results.Count == 0)
            return;

        var valuesRoot = EnsureAutoFillStepValues();
        foreach (var section in new[] { "投资成本", "费用", "效益" })
        {
            if (!results.TryGetValue(section, out var secValue) || secValue is not JsonObject secObj)
                continue;
            ApplySectionParamsToFillStepValues(valuesRoot, section, secObj);
        }
    }

    private void ApplyFilledParameters(IReadOnlyList<ParameterMatch> filledParameters)
    {
        if (filledParameters.Count == 0)
            return;

        var valuesRoot = EnsureAutoFillStepValues();
        foreach (var p in filledParameters)
        {
            var section = (p.Section ?? "").Trim();
            var item = (p.Item ?? "").Trim();
            var year = (p.Year ?? "").Trim();
            var paramName = (p.ParameterName ?? "").Trim();
            var value = (p.WorkflowValue ?? "").Trim();
            if (string.IsNullOrWhiteSpace(section) || string.IsNullOrWhiteSpace(item) ||
                string.IsNullOrWhiteSpace(year) || string.IsNullOrWhiteSpace(paramName))
                continue;
            if (string.IsNullOrWhiteSpace(value) || value == "<>")
                continue;
            SetFillStepParamValue(valuesRoot, section, item, year, paramName, value);
        }
    }

    private JsonObject EnsureAutoFillStepValues()
    {
        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        if (info["填充节点"] is not JsonObject fillNode)
        {
            fillNode = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["steps"] = new JsonObject()
            };
            info["填充节点"] = fillNode;
        }
        else
        {
            if (fillNode["schemaVersion"] == null)
                fillNode["schemaVersion"] = 1;
            if (fillNode["steps"] is not JsonObject)
                fillNode["steps"] = new JsonObject();
        }

        var steps = fillNode["steps"] as JsonObject ?? new JsonObject();
        fillNode["steps"] = steps;

        const string stepKey = "autofill";
        if (fillNode[stepKey] is not JsonObject step)
        {
            if (steps[stepKey] is JsonObject legacyStep)
            {
                step = legacyStep;
                steps.Remove(stepKey);
                fillNode[stepKey] = step;
            }
            else
            {
                step = new JsonObject
                {
                    ["title"] = "自动填充",
                    ["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    ["values"] = new JsonObject()
                };
                fillNode[stepKey] = step;
            }
        }
        else
        {
            step["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            if (step["values"] is not JsonObject)
                step["values"] = new JsonObject();
        }

        return step["values"] as JsonObject ?? new JsonObject();
    }

    private static void ApplySectionParamsToFillStepValues(JsonObject valuesRoot, string section, JsonObject sectionObj)
    {
        foreach (var itemEntry in sectionObj)
        {
            var itemName = (itemEntry.Key ?? "").Trim();
            if (string.IsNullOrWhiteSpace(itemName) || itemName == "合计" || itemName == "prompt")
                continue;

            if (itemEntry.Value is not JsonObject itemObj)
                continue;

            if (itemObj["参数"] is not JsonObject paramsObj)
                continue;

            foreach (var yearEntry in paramsObj)
            {
                var year = (yearEntry.Key ?? "").Trim();
                if (string.IsNullOrWhiteSpace(year))
                    continue;

                if (yearEntry.Value is not JsonObject yearObj)
                    continue;

                foreach (var paramEntry in yearObj)
                {
                    var paramName = (paramEntry.Key ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(paramName))
                        continue;

                    var rawText = (paramEntry.Value?.ToString() ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(rawText) || rawText == "<>")
                        continue;

                    SetFillStepParamValue(valuesRoot, section, itemName, year, paramName, rawText);
                }
            }
        }
    }

    private static JsonNode? CloneJsonNode(JsonNode? node)
    {
        if (node == null)
            return null;
        if (node.Parent != null)
            return JsonNode.Parse(node.ToJsonString());
        return node.DeepClone();
    }

    private void SyncProjectResultToInfoFillResult()
    {
        if (_projectDocument.Root["项目结果"] is not JsonObject projectResult)
            return;

        var info = _projectDocument.Root["项目信息"] as JsonObject;
        if (info == null)
        {
            info = new JsonObject();
            _projectDocument.Root["项目信息"] = info;
        }

        if (info["填充节点"] is not JsonObject fillNode)
        {
            fillNode = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["steps"] = new JsonObject()
            };
            info["填充节点"] = fillNode;
        }

        fillNode["result"] = projectResult.DeepClone();
    }

    private static void SetFillStepParamValue(JsonObject valuesRoot, string section, string item, string year, string paramName, string value)
    {
        var sec = (section ?? "").Trim();
        var it = (item ?? "").Trim();
        var y = (year ?? "").Trim();
        var p = (paramName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(sec) || string.IsNullOrWhiteSpace(it) ||
            string.IsNullOrWhiteSpace(y) || string.IsNullOrWhiteSpace(p))
            return;

        if (valuesRoot[sec] is not JsonObject secObj)
        {
            secObj = new JsonObject();
            valuesRoot[sec] = secObj;
        }

        if (secObj[it] is not JsonObject itemObj)
        {
            itemObj = new JsonObject();
            secObj[it] = itemObj;
        }

        if (itemObj["参数"] is not JsonObject byYear)
        {
            byYear = new JsonObject();
            itemObj["参数"] = byYear;
        }

        if (byYear[y] is not JsonObject yearObj)
        {
            yearObj = new JsonObject();
            byYear[y] = yearObj;
        }

        yearObj[p] = value ?? "";
    }

    private void MergeLlmResultsToProjectResult(Dictionary<string, object> normalized)
    {
        if (normalized.Count == 0)
            return;

        if (_projectDocument.Root["项目结果"] is not JsonObject projectResult)
        {
            projectResult = new JsonObject();
            _projectDocument.Root["项目结果"] = projectResult;
        }

        var add = new JsonObject();
        foreach (var kvp in normalized)
        {
            add[kvp.Key] = kvp.Value is JsonNode n
                ? CloneJsonNode(n)
                : JsonValue.Create(kvp.Value?.ToString() ?? "");
        }

        DeepMergeExistingJsonObject(projectResult, add);
    }

    private static Dictionary<string, object> UnwrapResultContainer(Dictionary<string, object> results)
    {
        if (results.Count == 0)
            return results;

        if (results.TryGetValue("result", out var r) && r is JsonObject ro)
            return JsonObjectToDictionary(ro);

        if (results.TryGetValue("项目结果", out var pr) && pr is JsonObject pro)
            return JsonObjectToDictionary(pro);

        return results;
    }

    private static Dictionary<string, object> JsonObjectToDictionary(JsonObject obj)
    {
        var dict = new Dictionary<string, object>();
        foreach (var kvp in obj)
            dict[kvp.Key] = kvp.Value ?? "";
        return dict;
    }

    /// <summary>
    /// 从工作流填充服务中收集所有已填写的工作流参数，整理为字典格式
    /// </summary>
    /// <returns>包含所有工作流已填参数的字典，键为参数名，值为参数值</returns>
    private Dictionary<string, object> CollectWorkflowData()
    {
        var result = new Dictionary<string, object>();
        var fromService = _workflowFillService.GetFilledParameters();

        foreach (var kvp in fromService)
            result[kvp.Key] = kvp.Value;

        var fromFillSteps = CollectWorkflowDataFromFillSteps();
        foreach (var kvp in fromFillSteps)
        {
            if (!result.ContainsKey(kvp.Key))
                result[kvp.Key] = kvp.Value;
        }

        return result;
    }

    private Dictionary<string, object> CollectWorkflowDataFromFillSteps()
    {
        var result = new Dictionary<string, object>();

        if (_projectDocument.Root["项目信息"] is not JsonObject info)
            return result;
        if (info["填充节点"] is not JsonObject fillNode)
            return result;
        if (fillNode["steps"] is not JsonObject steps)
            return result;

        foreach (var step in steps)
        {
            if (step.Value is not JsonObject stepObj)
                continue;
            if (stepObj["values"] is not JsonObject values)
                continue;

            foreach (var kvp in values)
                result[kvp.Key] = kvp.Value ?? "";
        }

        return result;
    }

    /// <summary>
    /// 从项目文档的根节点中收集原始业务数据，包括投资成本、费用、效益等核心模块
    /// 同时会从填充节点.autofill.values中读取已填写的数据进行合并
    /// </summary>
    /// <returns>包含所有原始业务数据的字典，按模块分类存储</returns>
    private Dictionary<string, object> CollectOriginalData(bool includeExistingAutoFillValues)
    {
        var result = new Dictionary<string, object>();
        var sections = new[] { "投资成本", "费用", "效益" };

        foreach (var section in sections)
        {
            var sectionData = new Dictionary<string, object>();

            if (_projectDocument.Root[section] is JsonObject obj)
            {
                foreach (var kvp in obj)
                {
                    if (kvp.Key == "计算结果" || kvp.Key == "合计")
                        continue;

                    if (kvp.Key == "prompt")
                    {
                        sectionData[kvp.Key] = ConvertPromptToString(kvp.Value);
                    }
                    else
                    {
                        var filteredItem = FilterCalculationResults(kvp.Value);
                        if (filteredItem != null)
                            sectionData[kvp.Key] = filteredItem;
                    }
                }
            }

            if (includeExistingAutoFillValues)
                MergeFillStepValuesToSection(section, sectionData);

            if (sectionData.Count > 0)
            {
                result[section] = sectionData;
            }
        }

        return result;
    }

    private void AddToArraySafely(JsonArray targetArray, JsonNode? item)
    {
        if (item == null)
            return;

        try
        {
            if (item is JsonObject obj)
            {
                var jsonStr = obj.ToJsonString();
                var parsed = JsonNode.Parse(jsonStr);
                if (parsed != null)
                    targetArray.Add(parsed);
            }
            else if (item is JsonArray arr)
            {
                var jsonStr = arr.ToJsonString();
                var parsed = JsonNode.Parse(jsonStr);
                if (parsed != null)
                    targetArray.Add(parsed);
            }
            else
            {
                var jsonStr = item.ToJsonString();
                var parsed = JsonNode.Parse(jsonStr);
                if (parsed != null)
                    targetArray.Add(parsed);
            }
        }
        catch (System.Text.Json.JsonException)
        {
            var fallbackStr = item.ToString();
            if (!string.IsNullOrEmpty(fallbackStr))
            {
                targetArray.Add(JsonValue.Create(fallbackStr));
            }
        }
    }

    private object? FilterCalculationResults(object? value)
    {
        if (value is JsonObject jsonObj)
        {
            var filteredObj = new JsonObject();
            bool hasContent = false;

            foreach (var kvp in jsonObj)
            {
                if (kvp.Key == "计算结果")
                    continue;

                var filteredValue = FilterCalculationResults(kvp.Value);
                if (filteredValue != null)
                {
                    var nodeValue = filteredValue as JsonNode;
                    if (nodeValue != null)
                    {
                        filteredObj[kvp.Key] = nodeValue;
                    }
                    else
                    {
                        filteredObj[kvp.Key] = JsonValue.Create(filteredValue.ToString() ?? "");
                    }
                    hasContent = true;
                }
            }

            return hasContent ? filteredObj : null;
        }

        if (value is JsonArray jsonArray)
        {
            var filteredArray = new JsonArray();
            foreach (var item in jsonArray)
            {
                if (item != null)
                {
                    var itemStr = item.ToString() ?? "";
                    if (!string.IsNullOrEmpty(itemStr))
                    {
                        if ((itemStr.StartsWith("\"") && itemStr.EndsWith("\"")) ||
                            itemStr.Contains("\\u") || itemStr.Contains("\\n") || itemStr.Contains("\\r"))
                        {
                            try
                            {
                                var jsonStr = $"\"{itemStr.Trim('"').Replace("\"", "\\\"")}\"";
                                var decoded = JsonSerializer.Deserialize<string>(jsonStr, new JsonSerializerOptions
                                {
                                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                                });
                                if (decoded != null)
                                    filteredArray.Add(JsonValue.Create(decoded));
                            }
                            catch
                            {
                                AddToArraySafely(filteredArray, item);
                            }
                        }
                        else
                        {
                            AddToArraySafely(filteredArray, item);
                        }
                    }
                    else
                    {
                        AddToArraySafely(filteredArray, item);
                    }
                }
            }
            return filteredArray;
        }

        if (value is JsonValue jsonValue)
        {
            var strValue = jsonValue.ToString() ?? "";
            strValue = strValue.Trim('"');
            if ((strValue.StartsWith("[") && strValue.EndsWith("]")) ||
                strValue.Contains("\\u") || strValue.Contains("\\n"))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<JsonNode>(strValue);
                    if (parsed != null)
                    {
                        return FilterCalculationResults(parsed as object);
                    }
                }
                catch { }
            }
        }

        if (value is JsonNode node)
        {
            if (node.Parent != null)
            {
                return JsonValue.Create(node.ToString() ?? "");
            }
            return node;
        }

        return value;
    }

    private JsonObject? GetAutoFillStepValues()
    {
        if (_projectDocument.Root["项目信息"] is not JsonObject projectInfo)
            return null;

        if (projectInfo["填充节点"] is not JsonObject fillNode)
            return null;

        if (fillNode["steps"] is not JsonObject steps)
            return null;

        if (fillNode["autofill"] is JsonObject step)
            return step["values"] as JsonObject;

        if (steps["autofill"] is JsonObject legacyStep)
        {
            fillNode["autofill"] = legacyStep;
            steps.Remove("autofill");
            return legacyStep["values"] as JsonObject;
        }

        return null;
    }

    private void MergeFillStepValuesToSection(string section, Dictionary<string, object> sectionData)
    {
        var stepValues = GetAutoFillStepValues();
        if (stepValues == null)
            return;

        if (stepValues[section] is not JsonObject fillSection)
            return;

        foreach (var kvp in fillSection)
        {
            var itemName = kvp.Key;
            if (!sectionData.ContainsKey(itemName))
                continue;

            var sourceItem = sectionData[itemName];
            var fillItem = kvp.Value;

            sectionData[itemName] = MergeItemData(sourceItem, fillItem);
        }
    }

    private object MergeItemData(object sourceItem, object? fillItem)
    {
        if (fillItem is not JsonObject fillObj)
            return sourceItem;

        if (sourceItem is JsonObject sourceObj)
        {
            var result = CloneJsonObject(sourceObj);

            if (sourceObj.TryGetPropertyValue("参数", out var sourceParams) && 
                sourceParams is JsonObject sourceParamsObj &&
                fillObj.TryGetPropertyValue("参数", out var fillParams) && 
                fillParams is JsonObject fillParamsObj)
            {
                var mergedParams = CloneJsonObject(sourceParamsObj);

                foreach (var yearEntry in fillParamsObj)
                {
                    var year = yearEntry.Key;
                    var fillYearObj = yearEntry.Value as JsonObject;
                    if (fillYearObj == null)
                        continue;

                    if (mergedParams[year] is not JsonObject mergedYearObj)
                    {
                        mergedYearObj = new JsonObject();
                        mergedParams[year] = mergedYearObj;
                    }
                    else
                    {
                        mergedYearObj = CloneJsonObject(mergedYearObj);
                        mergedParams[year] = mergedYearObj;
                    }

                    foreach (var paramEntry in fillYearObj)
                    {
                        var paramName = paramEntry.Key;
                        var paramValue = paramEntry.Value?.ToString() ?? "";
                        if (!string.IsNullOrEmpty(paramValue) && paramValue != "<>")
                        {
                            var valueToAdd = paramEntry.Value;
                            if (valueToAdd is JsonNode node && node.Parent != null)
                            {
                                valueToAdd = JsonValue.Create(paramValue);
                            }
                            else if (valueToAdd != null)
                            {
                                var nodeValue = valueToAdd as JsonNode;
                                if (nodeValue != null && nodeValue.Parent != null)
                                {
                                    valueToAdd = JsonValue.Create(paramValue);
                                }
                            }
                            mergedYearObj[paramName] = valueToAdd;
                        }
                    }
                }

                var mergedParamsNode = mergedParams as JsonNode;
                if (mergedParamsNode != null && mergedParamsNode.Parent != null)
                {
                    var tempJson = mergedParams.ToJsonString();
                    mergedParams = JsonNode.Parse(tempJson) as JsonObject ?? new JsonObject();
                }
                result["参数"] = mergedParams;
            }

            return result;
        }

        return sourceItem;
    }

    private JsonObject CloneJsonObject(JsonObject source)
    {
        var clone = new JsonObject();
        foreach (var kvp in source)
        {
            var value = kvp.Value;
            if (value is JsonObject obj)
            {
                clone[kvp.Key] = CloneJsonObject(obj);
            }
            else if (value is JsonArray arr)
            {
                clone[kvp.Key] = CloneJsonArray(arr);
            }
            else
            {
                clone[kvp.Key] = JsonValue.Create(value?.ToString() ?? "");
            }
        }
        return clone;
    }

    private JsonArray CloneJsonArray(JsonArray source)
    {
        var clone = new JsonArray();
        foreach (var item in source)
        {
            if (item is JsonObject obj)
            {
                clone.Add(CloneJsonObject(obj));
            }
            else if (item is JsonArray arr)
            {
                clone.Add(CloneJsonArray(arr));
            }
            else
            {
                clone.Add(JsonValue.Create(item?.ToString() ?? ""));
            }
        }
        return clone;
    }

    private JsonObject? GetFillNodeResult()
    {
        if (_projectDocument.Root["项目信息"] is not JsonObject projectInfo)
            return null;

        if (projectInfo["填充节点"] is not JsonObject fillNode)
            return null;

        return fillNode["result"] as JsonObject;
    }

    /// &lt;summary&gt;
    /// 将prompt值（可能是数组或字符串）转换为字符串
    /// &lt;/summary&gt;
    /// &lt;param name="promptValue"&gt;prompt值&lt;/param&gt;
    /// &lt;returns&gt;转换后的字符串&lt;/returns&gt;
    private string ConvertPromptToString(JsonNode? promptValue)
    {
        if (promptValue == null)
            return "";

        if (promptValue is JsonArray jsonArray)
        {
            List<string> lines = new List<string>();
            foreach (JsonNode? item in jsonArray)
            {
                if (item != null)
                {
                    var itemStr = item.ToString() ?? "";
                    try
                    {
                        if (itemStr.StartsWith("\"") && itemStr.EndsWith("\""))
                        {
                            itemStr = JsonSerializer.Deserialize<string>(itemStr, new JsonSerializerOptions
                            {
                                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                            }) ?? itemStr;
                        }
                        else
                        {
                            var tempJson = $"[{itemStr}]";
                            var arr = JsonSerializer.Deserialize<string[]>(tempJson, new JsonSerializerOptions
                            {
                                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                            });
                            itemStr = arr?.FirstOrDefault() ?? itemStr;
                        }
                    }
                    catch
                    {
                        itemStr = itemStr.Trim('"');
                    }
                    lines.Add(itemStr);
                }
            }
            return string.Join("\n", lines);
        }

        var str = promptValue.ToString() ?? "";
        try
        {
            if (str.StartsWith("\"") && str.EndsWith("\""))
            {
                str = JsonSerializer.Deserialize<string>(str, new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }) ?? str;
            }
        }
        catch
        {
            str = str.Trim('"');
        }
        return str;
    }

    /// <summary>
    /// 获取全局提示词内容
    /// 从项目信息.defaultprompt读取
    /// </summary>
    private string GetGlobalPrompt()
    {
        var projectInfo = _projectDocument.Root["项目信息"] as JsonObject;
        if (projectInfo != null)
        {
            var defaultPrompt = projectInfo["defaultprompt"] as JsonObject;
            if (defaultPrompt != null)
            {
                // 优先读取prompt_default_text字段
                var content = defaultPrompt["prompt_default_text"]?.ToString();
                if (!string.IsNullOrWhiteSpace(content))
                    return content;
                
                // 如果没有特定字段，尝试读取prompt字段
                content = defaultPrompt["prompt"]?.ToString();
                if (!string.IsNullOrWhiteSpace(content))
                    return content;
            }
        }
        
        return string.Empty;
    }

    /// <summary>
    /// 构建发送给LLM的基础提示词，整合工作流参数、原始业务数据、项目基本信息和输出要求
    /// </summary>
    /// <param name="workflowData">收集到的工作流已填参数字典</param>
    /// <param name="originalData">收集到的原始业务数据字典</param>
    /// <returns>拼接完成的完整基础提示词字符串</returns>
    private string BuildBasePrompt(Dictionary<string, object> workflowData, Dictionary<string, object> originalData)
    {
        return BuildBasePrompt(workflowData, originalData, null);
    }

    private string BuildBasePrompt(Dictionary<string, object> workflowData, Dictionary<string, object> originalData, 
                                   ParameterValidationResult? validationResult)
    {
        var prompt = new StringBuilder();

        prompt.AppendLine("【全局提示词】");
        prompt.AppendLine(GetGlobalPrompt());
        prompt.AppendLine();

        prompt.AppendLine("【工作流填写参数】（来自工作流填充服务 + 填充节点.steps）");
        prompt.AppendLine(SerializeJson(workflowData));
        prompt.AppendLine();

        prompt.AppendLine("【原节点参数及其计算说明】");
        foreach (var section in new[] { "投资成本", "费用", "效益" })
        {
            if (originalData.TryGetValue(section, out var sectionObj) && sectionObj is Dictionary<string, object> sectionData)
            {
                prompt.AppendLine($"【{section}】");
                foreach (var kvp in sectionData)
                {
                    if (kvp.Key == "prompt" || kvp.Key == "合计")
                        continue;
                    
                    var filteredData = FilterUnfilledParameters(section, kvp.Key, kvp.Value, validationResult);
                    if (filteredData != null)
                        prompt.AppendLine($"{kvp.Key}: {SerializeJson(filteredData)}");
                }
                prompt.AppendLine();
            }
        }

        prompt.AppendLine("【项目基本信息】");
        var projectInfo = _projectDocument.Root["项目信息"] as JsonObject;
        if (projectInfo != null)
        {
            prompt.AppendLine($"项目名称：{projectInfo["项目名称"]?.ToString() ?? ""}");
            prompt.AppendLine($"项目计算期：{projectInfo["项目计算期"]?.ToString() ?? ""}年");
            prompt.AppendLine($"项目投资期：{projectInfo["项目投资期"]?.ToString() ?? ""}年");
            prompt.AppendLine($"项目起始时间：{projectInfo["项目起始时间"]?.ToString() ?? ""}");
            prompt.AppendLine($"折现率：{projectInfo["折现率（%）"]?.ToString() ?? ""}%");
        }
        prompt.AppendLine();

        if (validationResult != null)
        {
            prompt.AppendLine("【参数填充状态】");
            prompt.AppendLine($"已从工作流填充：{validationResult.FilledParameters.Count(p => !p.AlreadyFilled)} 个参数");
            prompt.AppendLine($"原始已填充：{validationResult.FilledParameters.Count(p => p.AlreadyFilled)} 个参数");
            prompt.AppendLine($"待填充（需LLM）：{validationResult.UnfilledParameters.Count} 个参数");
            prompt.AppendLine();
        }

        var outputConfig = GetOutputConfig();
        if (!string.IsNullOrWhiteSpace(outputConfig.Title))
        {
            prompt.AppendLine($"【{outputConfig.Title}】");
            if (!string.IsNullOrWhiteSpace(outputConfig.Text))
                prompt.AppendLine(outputConfig.Text);
        }
        
        prompt.AppendLine(GenerateDynamicOutputFormat());
        
        if (!string.IsNullOrWhiteSpace(outputConfig.Note))
            prompt.AppendLine(outputConfig.Note);

        return prompt.ToString();
    }

    private object? FilterUnfilledParameters(string section, string itemName, object itemData, 
                                             ParameterValidationResult? validationResult)
    {
        if (validationResult == null)
            return itemData;

        if (itemData is JsonObject jsonObj)
        {
            var result = new JsonObject();
            bool hasUnfilled = false;

            foreach (var kvp in jsonObj)
            {
                if (kvp.Key == "参数" && kvp.Value is JsonObject paramsObj)
                {
                    var filteredParams = new JsonObject();
                    foreach (var yearEntry in paramsObj)
                    {
                        var year = yearEntry.Key;
                        if (yearEntry.Value is JsonObject yearObj)
                        {
                            var filteredYear = new JsonObject();
                            foreach (var paramEntry in yearObj)
                            {
                                var paramName = paramEntry.Key;
                                var paramValue = paramEntry.Value?.ToString() ?? "";

                                if (paramValue == "<>")
                                {
                                    var match = validationResult.FilledParameters.FirstOrDefault(
                                        p => p.Section == section && p.Item == itemName && 
                                             p.Year == year && p.ParameterName == paramName &&
                                             !string.IsNullOrEmpty(p.WorkflowValue));
                                    
                                    if (match != null)
                                    {
                                        filteredYear[paramName] = match.WorkflowValue;
                                    }
                                    else
                                    {
                                        filteredYear[paramName] = paramValue;
                                        hasUnfilled = true;
                                    }
                                }
                                else
                                {
                                    filteredYear[paramName] = paramValue;
                                }
                            }
                            if (filteredYear.Count > 0)
                                filteredParams[year] = filteredYear;
                        }
                    }
                    if (filteredParams.Count > 0)
                        result["参数"] = filteredParams;
                }
                else
                {
                    result[kvp.Key] = kvp.Value;
                }
            }

            return hasUnfilled ? result : null;
        }

        return itemData;
    }
    
    /// <summary>
    /// 获取输出配置信息
    /// 从项目信息.defaultprompt读取
    /// </summary>
    private OutputConfig GetOutputConfig()
    {
        var projectInfo = _projectDocument.Root["项目信息"] as JsonObject;
        if (projectInfo != null)
        {
            var defaultPrompt = projectInfo["defaultprompt"] as JsonObject;
            if (defaultPrompt != null)
            {
                return new OutputConfig
                {
                    Title = defaultPrompt["prompt_output_title"]?.ToString() ?? 
                            defaultPrompt["output_title"]?.ToString() ?? string.Empty,
                    Text = defaultPrompt["prompt_output_text"]?.ToString() ?? 
                           defaultPrompt["output_text"]?.ToString() ?? string.Empty,
                    Note = defaultPrompt["prompt_output_note"]?.ToString() ?? 
                           defaultPrompt["output_note"]?.ToString() ?? string.Empty
                };
            }
        }
        
        return new OutputConfig();
    }
    
    /// <summary>
    /// 输出配置信息
    /// </summary>
    private class OutputConfig
    {
        public string? Title { get; set; }
        public string? Text { get; set; }
        public string? Note { get; set; }
    }
    
    /// <summary>
    /// 根据当前项目的实际数据结构动态生成输出格式
    /// </summary>
    private string GenerateDynamicOutputFormat()
    {
        var sb = new StringBuilder();
        
        sb.AppendLine("## 需填写标记说明");
        sb.AppendLine("在【原节点参数及其计算说明】中，标记为\"<>\"的参数表示需要您填充的数值，请根据项目信息和工作流参数进行估算和填写。");
        sb.AppendLine();
        sb.AppendLine("## 输出格式要求");
        sb.AppendLine("请严格按照以下JSON格式输出填充结果：");
        sb.AppendLine("- 只输出JSON（不要包含任何解释性文字、步骤、推理或思考过程）");
        sb.AppendLine("- 不要使用Markdown代码块（不要输出```json / ```）");
        sb.AppendLine("- 输出必须以“{”开头，以“}”结尾");
        sb.AppendLine();
        sb.AppendLine("{");
        sb.AppendLine("  \"投资成本\": {");
        sb.AppendLine("    \"<子项名称>\": {");
        sb.AppendLine("      \"参数\": {");
        sb.AppendLine("        \"<年份>\": {");
        sb.AppendLine("          \"<参数名>\": <数值>");
        sb.AppendLine("        }");
        sb.AppendLine("      }");
        sb.AppendLine("    }");
        sb.AppendLine("  },");
        sb.AppendLine("  \"费用\": {");
        sb.AppendLine("    \"<子项名称>\": {");
        sb.AppendLine("      \"参数\": {");
        sb.AppendLine("        \"<年份>\": {");
        sb.AppendLine("          \"<参数名>\": <数值>");
        sb.AppendLine("        }");
        sb.AppendLine("      }");
        sb.AppendLine("    }");
        sb.AppendLine("  },");
        sb.AppendLine("  \"效益\": {");
        sb.AppendLine("    \"<子项名称>\": {");
        sb.AppendLine("      \"参数\": {");
        sb.AppendLine("        \"<年份>\": {");
        sb.AppendLine("          \"<参数名>\": <数值>");
        sb.AppendLine("        }");
        sb.AppendLine("      }");
        sb.AppendLine("    }");
        sb.AppendLine("  }");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("## 格式说明");
        sb.AppendLine("- `<子项名称>`: 对应【原节点参数及其计算说明】中的子项名称（如\"建安费\"、\"运营维护费\"等）");
        sb.AppendLine("- `<年份>`: 年份字符串（如\"2027年\"、\"2028年\"等）");
        sb.AppendLine("- `<参数名>`: 参数名称（如\"调整费率\"、\"可变成本\"等）");
        sb.AppendLine("- `<数值>`: 填充的数值，可以是整数或小数");
        sb.AppendLine();
        sb.AppendLine("## 输出规则");
        sb.AppendLine("1. 只填充【原节点参数及其计算说明】中标记为\"<>\"的参数");
        sb.AppendLine("2. 已有的非\"<>\"参数无需重复输出");
        sb.AppendLine("3. 数值类型保持为数字（不要加引号）");
        sb.AppendLine("4. 货币单位统一为\"万元\"，保留两位小数");
        sb.AppendLine("5. 严格保持JSON格式正确，确保可以被JSON解析器正确解析");
        sb.AppendLine("6. 输出中禁止出现任何\"单位\"、\"公式\"、\"prompt\"字段或内容；只允许输出上述结构中的\"参数\"及其数值");
        
        return sb.ToString();
    }
    
    public static string ExtractJsonOnly(string response)
    {
        if (string.IsNullOrWhiteSpace(response))
            return "";

        response = ExtractSsePayloadIfAny(response);
        var jsonMatch = Regex.Match(response, @"```(?:json)?\s*(.*?)\s*```", RegexOptions.Singleline);
        var jsonStr = jsonMatch.Success ? jsonMatch.Groups[1].Value : response;
        jsonStr = jsonStr?.Trim() ?? "";

        var first = jsonStr.IndexOf('{');
        var last = jsonStr.LastIndexOf('}');
        if (first >= 0 && last > first)
            jsonStr = jsonStr.Substring(first, last - first + 1);

        return jsonStr.Trim();
    }
    
    private bool ContainsFillMarker(string content)
    {
        return content.Contains("<>");
    }

    /// <summary>
    /// 从原始业务数据中提取所有出现的年份，去重后存储为哈希集合
    /// </summary>
    /// <param name="data">收集到的原始业务数据字典</param>
    /// <returns>包含所有唯一年份的哈希集合，避免重复的年份值</returns>
    private HashSet<string> ExtractAllYears(Dictionary<string, object> data)
    {
        // 初始化年份哈希集合，自动去重重复的年份值
        var years = new HashSet<string>();

        // 遍历原始数据中所有业务模块的值部分，逐个处理每个模块
        foreach (var section in data.Values)
        {
            // 如果当前模块的值不是字典格式，跳过该模块的处理
            if (section is not Dictionary<string, object> sectionData)
                continue;

            // 遍历当前模块字典中的所有键值对，提取年份信息
            foreach (var kvp in sectionData)
            {
                // 如果当前键是"prompt"计算说明，跳过该键，不需要从说明中提取年份
                if (kvp.Key == "prompt")
                    continue;

                // 调用辅助方法，从当前值中提取所有年份，添加到年份集合
                ExtractYearsFromValue(kvp.Value, years);
            }
        }

        // 返回收集到的所有唯一年份的哈希集合
        return years;
    }

    /// <summary>
    /// 从指定的值对象中提取所有年份键，添加到年份哈希集合中
    /// </summary>
    /// <param name="value">需要提取年份的源值对象，可能是JsonObject或字典</param>
    /// <param name="years">用于存储提取到的年份的哈希集合</param>
    private void ExtractYearsFromValue(object? value, HashSet<string> years)
    {
        // 首先判断当前值是否是System.Text.Json的JsonObject对象
        if (value is JsonObject jsonObj)
        {
            // 遍历JsonObject中的所有键，逐个判断是否为合法年份
            foreach (var kvp in jsonObj)
            {
                // 尝试将键解析为整数，如果成功则说明是年份格式，添加到集合
                if (int.TryParse(kvp.Key, out _))
                    years.Add(kvp.Key);
            }
        }
        // 如果不是JsonObject，判断是否是C#原生的字典对象
        else if (value is Dictionary<string, object> dict)
        {
            // 遍历字典中的所有键，逐个判断是否为合法年份
            foreach (var kvp in dict)
            {
                // 同样尝试解析为整数，合法年份则添加到集合中
                if (int.TryParse(kvp.Key, out _))
                    years.Add(kvp.Key);
            }
        }
    }

    /// <summary>
    /// 从原始业务数据中提取指定年份的所有相关数据，序列化为JSON字符串
    /// </summary>
    /// <param name="data">原始业务数据字典，包含所有模块的完整数据</param>
    /// <param name="year">需要提取的目标年份字符串</param>
    /// <returns>包含该年份所有业务数据的序列化JSON字符串</returns>
    private string ExtractYearData(Dictionary<string, object> data, string year)
    {
        // 初始化结果字典，用于存储当前年份的所有业务数据
        var result = new Dictionary<string, object>();

        // 遍历原始数据中的每个业务模块，逐个提取当前年份的数据
        foreach (var section in data)
        {
            // 如果当前模块的值不是字典格式，跳过该模块的处理
            if (section.Value is not Dictionary<string, object> sectionData)
                continue;

            // 初始化当前模块的年份数据字典，存储该模块下当前年份的所有参数
            var sectionYearData = new Dictionary<string, object>();
            // 遍历当前模块的所有键值对，逐个处理
            foreach (var kvp in sectionData)
            {
                // 如果是prompt计算说明，直接保留原始值添加到年份数据中
                if (kvp.Key == "prompt")
                    sectionYearData[kvp.Key] = kvp.Value;
                // 如果是JsonObject且包含当前年份的键，提取该年份的值
                else if (kvp.Value is JsonObject jsonObj && jsonObj.ContainsKey(year))
                    sectionYearData[kvp.Key] = jsonObj[year]?.ToString() ?? "";
                // 如果是字典且包含当前年份的键，提取该年份的值
                else if (kvp.Value is Dictionary<string, object> dict && dict.TryGetValue(year, out var yearValue))
                    sectionYearData[kvp.Key] = yearValue;
            }
            // 将当前模块的年份数据添加到结果字典中，以模块名为键
            result[section.Key] = sectionYearData;
        }

        // 将当前年份的所有数据序列化为JSON字符串返回
        return SerializeJson(result);
    }

    /// <summary>
    /// 解析LLM返回的响应字符串，提取结构化的JSON结果数据
    /// </summary>
    /// <param name="response">LLM返回的原始响应字符串，可能包含markdown格式的代码块</param>
    /// <returns>解析完成的结果字典，键为结果节点名，值为对应的节点数据</returns>
    private Dictionary<string, object> ParseResponse(string response)
    {
        // 初始化结果字典，存储解析完成的结构化数据
        var result = new Dictionary<string, object>();


        if (string.IsNullOrWhiteSpace(response))
        {
            return result;
        }

        try
        {
            var jsonStr = ExtractJsonOnly(response);
            

            if (string.IsNullOrWhiteSpace(jsonStr))
            {
                return result;
            }
            
            JsonObject? json = null;
            foreach (var candidate in new[]
                     {
                         jsonStr,
                         NormalizeJsonText(jsonStr)
                     }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct())
            {
                try
                {
                    json = JsonNode.Parse(candidate) as JsonObject;
                    if (json != null)
                        break;
                }
                catch
                {
                }
            }

            // 如果JSON解析成功，遍历所有键值对添加到结果字典中
            if (json != null)
            {
                RemoveDisallowedFields(json);
                foreach (var kvp in json)
                {
                    result[kvp.Key] = kvp.Value ?? "";
                    var valueText = kvp.Value is JsonNode node
                        ? node.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
                        : kvp.Value?.ToString() ?? "";
                }
            }
            else
            {
            }
        }
        catch (Exception ex)
        {
            // 解析过程中出现任何异常，输出调试日志，记录失败原因
        }

        // 返回解析完成的结果字典，即使解析失败也返回空字典避免流程中断
        return result;
    }

    private static string NormalizeJsonText(string jsonStr)
    {
        if (string.IsNullOrWhiteSpace(jsonStr))
            return "";

        var s = jsonStr.Trim();
        s = s.Replace('：', ':')
             .Replace('，', ',')
             .Replace('“', '"')
             .Replace('”', '"')
             .Replace('‘', '"')
             .Replace('’', '"');
        s = Regex.Replace(s, @",(\s*[}\]])", "$1");
        return s;
    }

    private static void RemoveDisallowedFields(JsonNode? node)
    {
        if (node == null)
            return;

        if (node is JsonObject obj)
        {
            foreach (var key in new[] { "prompt", "单位", "公式" })
            {
                if (obj.ContainsKey(key))
                    obj.Remove(key);
            }

            foreach (var kvp in obj.ToList())
                RemoveDisallowedFields(kvp.Value);
            return;
        }

        if (node is JsonArray arr)
        {
            foreach (var child in arr)
                RemoveDisallowedFields(child);
        }
    }

    private static string ExtractSsePayloadIfAny(string response)
    {
        if (string.IsNullOrWhiteSpace(response))
            return response;

        if (!response.Contains("data:", StringComparison.OrdinalIgnoreCase))
            return response;

        var payloads = new List<string>();
        using var reader = new StringReader(response);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                continue;

            var payload = trimmed.Substring(5).Trim();
            if (string.IsNullOrEmpty(payload))
                continue;

            if (string.Equals(payload, "[DONE]", StringComparison.OrdinalIgnoreCase))
                continue;

            payloads.Add(payload);
        }

        if (payloads.Count == 0)
            return response;

        for (var i = payloads.Count - 1; i >= 0; i--)
        {
            var p = payloads[i].Trim();
            if ((p.StartsWith("{") && p.EndsWith("}")) || (p.StartsWith("[") && p.EndsWith("]")))
                return p;
        }

        return payloads[^1];
    }

    /// <summary>
    /// 将指定的对象序列化为压缩格式的JSON字符串，无缩进和换行
    /// </summary>
    /// <param name="obj">需要序列化的任意对象</param>
    /// <returns>序列化完成的压缩格式JSON字符串</returns>
    private string SerializeJson(object? obj)
    {
        return JsonSerializer.Serialize(obj, new JsonSerializerOptions 
        { 
            WriteIndented = false,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    /// <summary>
    /// 从项目文档中获取当前项目的名称，用于日志和提示词中的项目标识
    /// </summary>
    /// <returns>项目名称字符串，如果获取失败则返回默认的"未命名项目"</returns>
    private string GetProjectName()
    {
        // 从项目文档根节点中提取项目信息模块的JsonObject
        var projectInfo = _projectDocument.Root["项目信息"] as JsonObject;
        // 尝试获取项目名称字段的值，空值则返回默认的未命名项目
        return projectInfo?["项目名称"]?.ToString() ?? "未命名项目";
    }

    /// <summary>
    /// 将完整的执行日志对象保存到本地项目目录的Logs文件夹中，持久化存储
    /// </summary>
    /// <param name="log">填充完成的执行日志对象，包含所有处理过程和结果数据</param>
    private void SaveExecutionLog(PromptChunkLog log)
    {
        try
        {
            
            // 拼接日志存储的目录路径：项目目录下的Logs/AutoFill文件夹
            var logDir = RuntimeOutputPaths.GetAutoFillLogsDirectory(_projectDocument);

            // 生成当前时间的时间戳，格式为年月日时分秒，用于日志文件的命名
            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            // 拼接日志文件的完整文件名，包含时间戳保证唯一性
            var fileName = $"prompt_chunks_{timestamp}.json";
            // 拼接日志文件的完整存储路径
            var filePath = Path.Combine(logDir, fileName);


            // 将日志对象序列化为带缩进的格式化JSON字符串，提升可读性
            var options = new JsonSerializerOptions 
            { 
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            
            try
            {
                var json = JsonSerializer.Serialize(log, options);
                // 将JSON字符串写入到指定的文件路径中
                File.WriteAllText(filePath, json);
            }
            catch (JsonException jsonEx)
            {
                throw;
            }
        }
        catch (Exception ex)
        {
            // 保存日志过程中出现异常，输出调试日志记录失败原因，不影响主流程
        }
    }
}

/// <summary>
/// 提示词分块的数据传输类，存储每个分块的核心属性
/// </summary>
public class PromptChunk
{
    public int Index { get; set; }
    public string Content { get; set; } = "";
    public List<string> Years { get; set; } = new();
    public int Tokens { get; set; }
    public bool IsLast { get; set; }
    public string? Section { get; set; }
    public string? Item { get; set; }
}

/// <summary>
/// 自动填充结果的返回类，封装自动填充流程的执行结果状态
/// </summary>
public class AutoFillResult
{
    /// <summary>
    /// 自动填充流程是否成功完成的标记
    /// </summary>
    public bool IsSuccess { get; }
    /// <summary>
    /// 流程成功时返回的所有结果数据字典，失败时为null
    /// </summary>
    public Dictionary<string, object>? Results { get; }
    /// <summary>
    /// 流程失败时返回的错误信息，成功时为null
    /// </summary>
    public string? ErrorMessage { get; }

    /// <summary>
    /// 自动填充结果的构造函数，初始化所有核心属性
    /// </summary>
    /// <param name="isSuccess">流程是否成功的标记</param>
    /// <param name="results">成功时的结果数据，失败时传null</param>
    /// <param name="errorMessage">失败时的错误信息，成功时传null</param>
    public AutoFillResult(bool isSuccess, Dictionary<string, object>? results, string? errorMessage)
    {
        IsSuccess = isSuccess;
        Results = results;
        ErrorMessage = errorMessage;
    }

    /// <summary>
    /// 创建成功的自动填充结果的静态工厂方法，简化成功结果的创建
    /// </summary>
    /// <param name="results">处理完成的结果数据字典</param>
    /// <returns>初始化完成的成功结果对象</returns>
    public static AutoFillResult Success(Dictionary<string, object> results) => new(true, results, null);
    /// <summary>
    /// 创建失败的自动填充结果的静态工厂方法，简化失败结果的创建
    /// </summary>
    /// <param name="error">流程失败的错误信息</param>
    /// <returns>初始化完成的失败结果对象</returns>
    public static AutoFillResult Failed(string error) => new(false, null, error);
}

/// <summary>
/// 提示词分块执行日志的主类，存储整个自动填充流程的所有日志信息
/// </summary>
public class PromptChunkLog
{
    /// <summary>
    /// 本次执行的唯一ID，用于标识不同的自动填充流程
    /// </summary>
    public string ExecutionId { get; set; } = "";
    /// <summary>
    /// 本次执行的启动时间，格式为yyyy-MM-dd HH:mm:ss
    /// </summary>
    public string ExecutionTime { get; set; } = "";
    /// <summary>
    /// 本次执行所属的项目名称，用于日志的项目归属
    /// </summary>
    public string ProjectName { get; set; } = "";
    /// <summary>
    /// 本次执行使用的基础提示词原文，用于复盘和排查
    /// </summary>
    public string BasePrompt { get; set; } = "";
    /// <summary>
    /// 本次执行生成的分块总数量，统计分块规模
    /// </summary>
    public int TotalChunks { get; set; }
    /// <summary>
    /// 每个分块的详细处理日志列表，记录每个分块的输入输出和状态
    /// </summary>
    public List<ChunkInfo> Chunks { get; set; } = new();
    /// <summary>
    /// 所有分块合并后的最终结果数据，流程完成后填充
    /// </summary>
    public Dictionary<string, object>? FinalResult { get; set; }
    /// <summary>
    /// 本次执行的整体状态，包括Running、Success、Failed等
    /// </summary>
    public string Status { get; set; } = "";
}

/// <summary>
/// 单个分块的处理日志类，记录每个分块的完整处理过程
/// </summary>
public class ChunkInfo
{
    /// <summary>
    /// 当前分块的索引，对应PromptChunk中的Index属性
    /// </summary>
    public int ChunkIndex { get; set; }
    /// <summary>
    /// 当前分块处理的所有年份列表，记录分块覆盖的年份范围
    /// </summary>
    public List<string> Years { get; set; } = new();
    /// <summary>
    /// 当前分块的总token数量，用于校验分块大小
    /// </summary>
    public int Tokens { get; set; }
    /// <summary>
    /// 当前分块发送给LLM的完整提示词内容
    /// </summary>
    public string PromptContent { get; set; } = "";
    /// <summary>
    /// LLM返回的原始响应字符串，记录模型的原始输出
    /// </summary>
    public string? LlmResponse { get; set; }
    /// <summary>
    /// 解析后的当前分块的结构化结果数据
    /// </summary>
    public Dictionary<string, object>? ParsedResult { get; set; }
    /// <summary>
    /// 当前分块处理过程中出现的错误信息，无错误则为null
    /// </summary>
    public string? ErrorMessage { get; set; }
}

/// <summary>
/// 自动填充流程的自定义异常类，用于抛出业务相关的异常信息
/// </summary>
public class AutoFillException : Exception
{
    /// <summary>
    /// 仅包含错误信息的构造函数，用于简单的业务异常
    /// </summary>
    /// <param name="message">异常的错误描述信息</param>
    public AutoFillException(string message) : base(message) { }
    /// <summary>
    /// 包含错误信息和内部异常的构造函数，用于包装底层异常
    /// </summary>
    /// <param name="message">异常的错误描述信息</param>
    /// <param name="innerException">底层的原始异常对象</param>
    public AutoFillException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// 参数验证结果类，存储参数匹配和填充状态的详细信息
/// </summary>
public class ParameterValidationResult
{
    public List<ParameterMatch> FilledParameters { get; set; } = new();
    public List<string> UnfilledParameters { get; set; } = new();
}

/// <summary>
/// 参数匹配信息类，存储单个参数的匹配详情
/// </summary>
public class ParameterMatch
{
    public string Section { get; set; } = "";
    public string Item { get; set; } = "";
    public string Year { get; set; } = "";
    public string ParameterName { get; set; } = "";
    public string WorkflowValue { get; set; } = "";
    public string OriginalValue { get; set; } = "";
    public bool AlreadyFilled { get; set; } = false;
}
