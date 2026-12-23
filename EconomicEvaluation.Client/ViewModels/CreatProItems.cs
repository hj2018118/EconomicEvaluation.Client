using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.Services;

namespace EconomicEvaluation.Client.ViewModels
{
    internal class CreatProItems
    {

        /// <summary>
        /// 从服务器加载模板并创建完整的项目JSON字符串，用于生成新项目的所有经济评估数据结构
        /// </summary>
        /// <param name="projectName">项目名称</param>
        /// <param name="projectTime">项目总计算期（年）</param>
        /// <param name="projectBulidTime">项目建设期/投资期（年）</param>
        /// <param name="projectBeginTime">项目起始年份</param>
        /// <param name="username">当前操作用户名</param>
        /// <param name="discountRate">项目折现率（百分比形式）</param>
        /// <param name="evaluationType">评价类型（国民经济评价/财务评价）</param>
        /// <param name="projectClasses">项目所属类型，用于匹配对应计算模板</param>
        /// <param name="projectMathTemplate">项目使用的计算模板名称</param>
        /// <param name="ct">取消令牌，用于中断异步操作</param>
        /// <returns>序列化后的完整项目JSON字符串，包含所有项目信息、参数和计算框架</returns>
        public static async Task<string> CreateProjectJsonFromServerAsync(
            string projectName,
            string projectTime,
            string projectBulidTime,
            string projectBeginTime,
            string username,
            string discountRate,
            string evaluationType,
            string projectClasses,
            string projectMathTemplate,
            CancellationToken ct)
        {
            var config = ConfigManager.Settings;
            var baseUri = ServerEndpointResolver.GetServerBaseUri(config);

            // 社区版模板源冻结：从客户端内置模板加载，不接入 Agent/服务端模板更新
            var useBundled = EditionFeatureService.Current == ProductEdition.Community && BundledTemplateSource.IsAvailable;

            JsonNode templateDetails;
            JsonNode infoTemplate;

            if (useBundled)
            {
                // 从内置模板加载模板详情与新项目信息模板
                var details = BundledTemplateSource.LoadTemplateDetails(projectClasses ?? "", projectMathTemplate ?? "")
                    ?? throw new InvalidOperationException("内置模板详情为空。");
                templateDetails = new JsonObject { ["data"] = details };
                infoTemplate = BundledTemplateSource.LoadNewProjectInfoTemplate()
                    ?? throw new InvalidOperationException("内置项目模板为空。");
            }
            else
            {
                // 拼接公式模板请求路径，添加URL编码的查询参数避免特殊字符问题
                var formulaTemplatePath = ServerEndpointResolver.NormalizePath(config.AllTemplatePath, "/templates/template-details")
                                  + "?username=" + Uri.EscapeDataString((username ?? "").Trim())
                                  + "&projectType=" + Uri.EscapeDataString(projectClasses ?? "")
                                  + "&templateName=" + Uri.EscapeDataString(projectMathTemplate ?? "");
                // 从服务器加载指定的计算模板详情
                templateDetails = await LoadJsonFromServerAsync(baseUri, formulaTemplatePath, ct);

                // 新项目基础信息模板的服务器路径，使用配置兜底默认值
                var newProjectInfoTemplatePath = ServerEndpointResolver.NormalizePath(config.NewProjectInfoTemplatePath, "/templates/new-project-info-template");
                // 从服务器加载新项目基础信息模板
                infoTemplate = await LoadJsonFromServerAsync(baseUri, newProjectInfoTemplatePath, ct);
            }
            // 验证模板详情节点格式正确，必须为JSON对象
            var templateDetailsObj = RequireObject(templateDetails, "模板详情");
            // 获取data节点下的模板数据
            var dataNode = RequireObject(templateDetailsObj["data"], "data节点");
            // 深拷贝模板数据，避免修改原始服务器返回的模板对象
            var alltemplateJson = dataNode.DeepClone() ?? throw new InvalidOperationException("模板为空。");

            // 从模板详情中提取计算公式部分（获取formulaTemplate）
            var formulaJson = alltemplateJson["formulaTemplate"];
            // 深拷贝基础模板作为当前项目的根JSON对象
            var projectJson = infoTemplate.DeepClone() ?? throw new InvalidOperationException("项目模板为空。");

            // 提取项目根节点中的"项目信息"对象，验证格式正确性
            var projectInfo = RequireObject(projectJson["项目信息"], "项目信息");
            // 将用户输入的项目基础信息填充到项目信息节点中
            projectInfo["项目名称"] = projectName;
            projectInfo["项目计算期"] = projectTime;
            projectInfo["项目投资期"] = projectBulidTime;
            projectInfo["项目起始时间"] = projectBeginTime;
            projectInfo["折现率（%）"] = discountRate;
            projectInfo["评价类型"] = evaluationType;
            projectInfo["项目类型"] = projectClasses;
            projectInfo["项目计算模版名称"] = projectMathTemplate;
            // 从计算模板中提取文档模板路径，填入项目信息
            projectInfo["文档模版"] = alltemplateJson["documentTemplate"]?.ToString() ?? "";

            /// <summary>
            /// 辅助方法：将任意JSON节点转换为合法的JsonObject或JsonArray，处理字符串形式的JSON
            /// </summary>
            /// <param name="node">待转换的原始JSON节点</param>
            /// <returns>转换后的JSON节点，转换失败则返回null</returns>
            static JsonNode? CoerceJsonObjectOrNull(JsonNode? node)
            {
                // 空节点直接返回null
                if (node is null)
                    return null;
                // 本身已是对象或数组，直接返回原节点
                if (node is JsonObject or JsonArray)
                    return node;
                // 处理字符串类型的JSON值，尝试解析为JSON节点
                if (node is JsonValue v)
                {
                    var s = (v.ToString() ?? "").Trim();
                    // 判断字符串是否以对象或数组的起始符号开头，过滤普通字符串
                    if (s.Length > 0 && (s.StartsWith("{", StringComparison.Ordinal) || s.StartsWith("[", StringComparison.Ordinal)))
                    {
                        try
                        {
                            // 解析字符串形式的JSON为JsonNode
                            return JsonNode.Parse(s);
                        }
                        catch
                        {
                            // 解析失败（非法JSON格式）返回null
                            return null;
                        }
                    }
                }
                // 不满足任何转换条件，返回null
                return null;
            }

            // 处理模板中的聊天工作流配置，深拷贝到项目中，转换失败则创建空对象
            projectInfo["chat提示工作流"] = (CoerceJsonObjectOrNull(alltemplateJson["chatWorkflow"])?.DeepClone()) ?? new JsonObject();
            // 处理模板中的默认提示词配置，深拷贝到项目中，转换失败则创建空对象
            projectInfo["defaultprompt"] = (CoerceJsonObjectOrNull(alltemplateJson["defaultPrompt"])?.DeepClone()) ?? new JsonObject();
            
            // 将字符串形式的时间参数转换为整数，用于后续时间轴生成
            int beginTime = int.Parse(projectBeginTime);
            int matchTime = int.Parse(projectTime);
            int buildTime = int.Parse(projectBulidTime);

            // 为投资成本生成时间轴结构，投资期从项目起始年开始，长度为建设期
            var investJson = FormulaParameterTime(formulaJson, "投资成本", beginTime, buildTime);
            projectJson["投资成本"] = investJson;

            // 为运营期费用生成时间轴结构，费用从建设期结束后开始，长度为运营期（总计算期-建设期）
            var costJson = FormulaParameterTime(formulaJson, "费用", beginTime + buildTime, matchTime - buildTime);
            projectJson["费用"] = costJson;

            // 为项目效益生成时间轴结构，效益与费用同期开始，长度同为运营期
            var benefitJson = FormulaParameterTime(formulaJson, "效益", beginTime + buildTime, matchTime - buildTime);
            projectJson["效益"] = benefitJson;

            // 验证项目根节点格式正确
            var projectObj = RequireObject(projectJson, "项目根节点");
            // 生成经济分析表的基础结构，包含所有经济流量、现金流等核心分析项的时间轴
            projectJson["经济分析表"] = JsonNode.Parse(JsonSerializer.Serialize(EconomicsParameter(projectObj, beginTime, matchTime), new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));

            // 初始化核心经济指标节点，所有指标初始值为占位符<>，待后续计算填充
            Dictionary<string, string> economicsIndex = new Dictionary<string, string>
            {
                ["累计净现值"] = "<>",
                ["动态回收期"] = "<>",
                ["内部收益率(IRR)"] = "<>",
                ["效费比"] = "<>"
            };
            projectJson["经济指标"] = JsonNode.Parse(JsonSerializer.Serialize(economicsIndex, new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
            // 初始化敏感性分析模块的结构，用于后续多维度敏感性测算
            projectJson["敏感性分析"] = SensibilityAnalysis();

            // 创建项目结果节点，用于存储项目分析结果
            projectJson["项目结果"] = CreateProjectResult(projectJson);

            // 配置JSON序列化选项，使用宽松编码器支持中文等特殊字符不转义
            var options = new JsonSerializerOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };

            // 将完整的项目JSON对象序列化为字符串返回
            return JsonSerializer.Serialize(projectJson, options);
        }

        /// <summary>
        /// 通用异步方法：从服务器指定路径加载JSON数据并解析为JsonNode对象
        /// </summary>
        /// <param name="baseUri">服务器基础地址</param>
        /// <param name="pathAndQuery">接口路径与查询参数</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>解析后的JSON节点对象</returns>
        private static async Task<JsonNode> LoadJsonFromServerAsync(Uri baseUri, string pathAndQuery, CancellationToken ct)
        {
            // 创建HttpClient实例，设置基础地址和20秒超时时间
            using var client = new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(20) };
            
            // 如果用户已登录，添加 Bearer 认证头
            if (!string.IsNullOrWhiteSpace(UserSession.Token))
            {
                client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", UserSession.Token);
            }
            
            // 发起GET请求获取服务器数据
            using var resp = await client.GetAsync(pathAndQuery, ct);
            // 读取响应内容为JSON字符串
            var json = await resp.Content.ReadAsStringAsync(ct);
            // 请求失败时抛出异常，携带服务器返回的错误详情
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException(json);

            // 解析JSON字符串为JsonNode对象
            var node = JsonNode.Parse(json);
            // 解析失败（返回空数据）时抛出异常
            return node ?? throw new InvalidOperationException("从服务器获取的模版数据无效，无法解析为 JsonNode。");
        }

        //投资成本、费用、效益、经济分析增加时间参数
        /// <summary>
        /// 为指定的财务模块（投资成本/费用/效益）生成时间轴结构，按年份初始化所有参数
        /// </summary>
        /// <param name="formulaJson">原始计算模板JSON节点</param>
        /// <param name="keyName">要处理的财务模块名称（"投资成本"/"费用"/"效益"）</param>
        /// <param name="beginTime">该模块的起始年份</param>
        /// <param name="numberTime">该模块的持续年限</param>
        /// <returns>填充了时间轴的财务模块JSON对象</returns>
        private static JsonObject FormulaParameterTime(JsonNode formulaJson, string keyName, int beginTime, int numberTime)
        {
            // 从模板中深拷贝指定财务模块的原始数据
            var source = formulaJson[keyName]?.DeepClone();
            // 验证该模块节点格式正确
            JsonObject InvestJson = RequireObject(source, keyName);

            // 增加计算结果
            //增加合计
            // 初始化合计行的年度结果字典，所有年度初始值为占位符
            Dictionary<string, string> mathResultAll = new Dictionary<string, string>();

            // 遍历该财务模块下的所有子项（如不同类型的投资项）
            foreach (var item in InvestJson)
            {
                // 跳过已存在的合计行，后续统一创建
                if (item.Key == "合计")
                    continue;
                // 跳过非对象类型的节点，仅处理合法的子项对象
                if (item.Value is not JsonObject itemObj)
                    continue;
                // 验证子项的参数列表为JSON数组，否则无法生成时间轴
                if (itemObj["参数"] is not JsonArray parameterName)
                    continue;

                // 存储该子项所有年度的参数值，结构为{年份:{参数名:参数值}}
                Dictionary<string, Dictionary<string, string>> data = new Dictionary<string, Dictionary<string, string>>();
                // 存储该子项所有年度的计算结果，结构为{年份:结果值}
                Dictionary<string, string> mathResult = new Dictionary<string, string>();
                // 按持续年限循环，为每一年生成参数和结果
                for (int i = beginTime; i < beginTime + numberTime; i++)
                {
                    // 存储当前年度的所有参数值，初始化为占位符<>
                    Dictionary<string, string> value = new Dictionary<string, string>();
                    // 遍历该子项的所有参数名，为每个参数初始化值
                    foreach (var key in parameterName)
                    {
                        var parameterKey = key?.ToString();
                        if (string.IsNullOrWhiteSpace(parameterKey))
                            continue;
                        value[parameterKey] = "<>";
                    }
                    // 将当前年度的参数集存入总数据字典
                    data[i + "年"] = value;
                    // 初始化当前年度的计算结果为占位符
                    mathResult[i + "年"] = "<>";
                    // 同步将当前年度添加到合计行的结果字典中
                    mathResultAll[i + "年"] = "<>";
                }
                // 将生成的年度参数数据替换原始的参数数组，完成时间轴转换
                itemObj["参数"] = JsonNode.Parse(JsonSerializer.Serialize(data, new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }));
                // 为该子项添加计算结果节点，存储每年的计算产出
                itemObj["计算结果"] = JsonNode.Parse(JsonSerializer.Serialize(mathResult, new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }));
            }

            // 为该财务模块添加合计行，存储所有年度的汇总结果
            InvestJson["合计"] = JsonNode.Parse(JsonSerializer.Serialize(mathResultAll, new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));

            // 返回处理完成的财务模块JSON对象
            return InvestJson;
        }

        /// <summary>
        /// 通用验证方法：检查JSON节点是否为非空的JsonObject，格式错误时抛出明确的异常信息
        /// </summary>
        /// <param name="node">待验证的JSON节点</param>
        /// <param name="name">节点的业务名称，用于异常提示</param>
        /// <returns>验证通过的JsonObject对象</returns>
        /// <exception cref="InvalidOperationException">节点为空或不是JsonObject时抛出，包含节点名称便于排查</exception>
        private static JsonObject RequireObject(JsonNode? node, string name)
        {
            if (node is JsonObject obj)
                return obj;
            throw new InvalidOperationException($"缺少或无效的节点：{name}");
        }

        /// <summary>
        /// 敏感性分析
        /// </summary>
        /// <returns></returns>
        private static JsonObject SensibilityAnalysis()
        {
            JsonObject InvestJson = new JsonObject();

            //设置折减系数
            List<string> discountRate = new List<string>();
            discountRate.Add("-20%");
            discountRate.Add("-10%");
            discountRate.Add("0%");
            discountRate.Add("10%");
            discountRate.Add("20%");

            //创建jsonObject
            foreach (var items in discountRate)
            {
                JsonObject InvestJsonItems = new JsonObject();
                foreach (var item in discountRate)
                {
                    JsonObject InvestJsonItem = new JsonObject();
                    InvestJsonItem["累积净现值"] = "<>";
                    InvestJsonItem["动态回收期"] = "<>";
                    InvestJsonItem["内部收益率(IRR)"] = "<>";
                    InvestJsonItem["效费比"] = "<>";
                    InvestJsonItems[item + "(费用)"] = InvestJsonItem;
                }
                InvestJson[items + "(效益)"] = InvestJsonItems;
            }

            return InvestJson;
        }

        /// <summary>
        /// 创建各经济参数
        /// </summary>
        /// <param name="projectParameter">项目参数</param>
        /// <param name="beginTime"></param>
        /// <param name="numberTime"></param>
        /// <returns></returns>
        private static Dictionary<string, Dictionary<string, Dictionary<string, string>>> EconomicsParameter(JsonObject projectParameter, int beginTime, int numberTime)
        {
            Dictionary<string, Dictionary<string, Dictionary<string, string>>> economicsParameter = new Dictionary<string, Dictionary<string, Dictionary<string, string>>>();

            //记录项
            List<List<string>> parameterName = new List<List<string>>();

            //投资成本项
            JsonObject investParameter = RequireObject(projectParameter["投资成本"], "投资成本");
            List<string> investName = new List<string>();
            investName.Add("投资成本");
            foreach (var item in investParameter)
            {
                investName.Add(item.Key.ToString());
            }
            parameterName.Add(investName);

            //费用
            JsonObject costParameter = RequireObject(projectParameter["费用"], "费用");
            List<string> costName = new List<string>();
            costName.Add("费用");
            foreach (var item in costParameter)
            {
                costName.Add(item.Key.ToString());
            }
            parameterName.Add(costName);

            //收益
            JsonObject benefitParameter = RequireObject(projectParameter["效益"], "效益");
            List<string> bendfitName = new List<string>();
            bendfitName.Add("效益");
            foreach (var item in benefitParameter)
            {
                bendfitName.Add(item.Key.ToString());
            }
            parameterName.Add(bendfitName);

            //经济指标
            List<string> economicsName = new List<string>();
            economicsName.Add("经济流量");
            economicsName.Add("现金流");
            economicsName.Add("净现值");
            economicsName.Add("累计净现值");
            parameterName.Add(economicsName);

            //创建项
            foreach (var items in parameterName)
            {
                Dictionary<string, Dictionary<string, string>> keyVaule = new Dictionary<string, Dictionary<string, string>>();
                for (int i = 1; i < items.Count; i++)
                {
                    Dictionary<string, string> timeItem = new Dictionary<string, string>();
                    for (int j = beginTime; j < beginTime + numberTime; j++)
                    {
                        timeItem[j.ToString() + "年"] = "<>";
                    }
                    keyVaule[items[i]] = timeItem;
                }
                economicsParameter[items[0]] = keyVaule;
            }
            return economicsParameter;
        }

        /// <summary>
        /// 创建项目结果    
        /// </summary>
        /// <param name="projectParameter">项目参数</param>
        /// <returns></returns>
        private static JsonObject CreateProjectResult(JsonNode projectParameter)
        {
            // 初始化项目结果节点
            JsonObject projectResultNode = new JsonObject();
            
            // 在项目结果节点下创建投资成本分类节点
            if (!projectResultNode.ContainsKey("投资成本"))
            {
                projectResultNode["投资成本"] = new JsonObject();
            }
            var investCostNode = RequireObject(projectResultNode["投资成本"], "投资成本");
            
            // 获取投资成本下所有项中的参数和计算结果
            JsonObject investParameter = RequireObject(projectParameter["投资成本"], "投资成本");
            
            // 遍历投资成本项，复制到投资成本节点
            foreach (var item in investParameter)
            {
                var itemName = item.Key.ToString();
                if (itemName != "计算公式" && itemName != "prompt")
                {
                    // 如果子项是JsonObject，需要过滤其中的元数据
                    if (item.Value is JsonObject subObj)
                    {
                        JsonObject filteredObj = new JsonObject();
                        foreach (var subItem in subObj)
                        {
                            var subItemName = subItem.Key.ToString();
                            if (subItemName != "计算公式" && subItemName != "prompt")
                            {
                                filteredObj[subItemName] = subItem.Value?.DeepClone();
                            }
                        }
                        investCostNode[itemName] = filteredObj;
                    }
                    else
                    {
                        investCostNode[itemName] = item.Value?.DeepClone();
                    }
                }
            }

            // 获取费用下所有项中的参数和计算结果
            // 费用项
            JsonObject costParameter = RequireObject(projectParameter["费用"], "费用");
            if (!projectResultNode.ContainsKey("费用"))
            {
                projectResultNode["费用"] = new JsonObject();
            }
            var costNode = RequireObject(projectResultNode["费用"], "费用");
            foreach (var item in costParameter)
            {
                var itemName = item.Key.ToString();
                if (itemName != "计算公式" && itemName != "prompt")
                {
                    // 如果子项是JsonObject，需要过滤其中的元数据
                    if (item.Value is JsonObject subObj)
                    {
                        JsonObject filteredObj = new JsonObject();
                        foreach (var subItem in subObj)
                        {
                            var subItemName = subItem.Key.ToString();
                            if (subItemName != "计算公式" && subItemName != "prompt")
                            {
                                filteredObj[subItemName] = subItem.Value?.DeepClone();
                            }
                        }
                        costNode[itemName] = filteredObj;
                    }
                    else
                    {
                        costNode[itemName] = item.Value?.DeepClone();
                    }
                }
            }

            // 效益项
            JsonObject benefitParameter = RequireObject(projectParameter["效益"], "效益");
            if (!projectResultNode.ContainsKey("效益"))
            {
                projectResultNode["效益"] = new JsonObject();
            }
            var benefitNode = RequireObject(projectResultNode["效益"], "效益");
            foreach (var item in benefitParameter)
            {
                var itemName = item.Key.ToString();
                if (itemName != "计算公式" && itemName != "prompt")
                {
                    // 如果子项是JsonObject，需要过滤其中的元数据
                    if (item.Value is JsonObject subObj)
                    {
                        JsonObject filteredObj = new JsonObject();
                        foreach (var subItem in subObj)
                        {
                            var subItemName = subItem.Key.ToString();
                            if (subItemName != "计算公式" && subItemName != "prompt")
                            {
                                filteredObj[subItemName] = subItem.Value?.DeepClone();
                            }
                        }
                        benefitNode[itemName] = filteredObj;
                    }
                    else
                    {
                        benefitNode[itemName] = item.Value?.DeepClone();
                    }
                }
            }

            // 经济分析表
            JsonObject economicsSheet = RequireObject(projectParameter["经济分析表"], "经济分析表");
            if (!projectResultNode.ContainsKey("经济分析表"))
            {
                projectResultNode["经济分析表"] = new JsonObject();
            }
            var economicsSheetNode = RequireObject(projectResultNode["经济分析表"], "经济分析表");
            foreach (var item in economicsSheet)
            {
                economicsSheetNode[item.Key] = item.Value?.DeepClone();
            }
            
            // 经济指标项
            JsonObject economicsIndicator = RequireObject(projectParameter["经济指标"], "经济指标");
            if (!projectResultNode.ContainsKey("经济指标"))
            {
                projectResultNode["经济指标"] = new JsonObject();
            }
            var economicsIndicatorNode = RequireObject(projectResultNode["经济指标"], "经济指标");
            foreach (var item in economicsIndicator)
            {
                economicsIndicatorNode[item.Key] = item.Value?.DeepClone();
            }

            // 敏感性分析表
            JsonObject sensitivitySheet = RequireObject(projectParameter["敏感性分析"], "敏感性分析");
            if (!projectResultNode.ContainsKey("敏感性分析"))
            {
                projectResultNode["敏感性分析"] = new JsonObject();
            }
            var sensitivityNode = RequireObject(projectResultNode["敏感性分析"], "敏感性分析");
            foreach (var item in sensitivitySheet)
            {
                sensitivityNode[item.Key] = item.Value?.DeepClone();
            }

            // 初始化文件管理节点，用于存储项目相关的文档、附件等文件信息
            if (!projectResultNode.ContainsKey("文档"))
            {
                projectResultNode["文档"] = "";
            }

            return projectResultNode;
        }


    }
}
