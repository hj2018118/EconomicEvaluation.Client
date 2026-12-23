using System;
using System.Collections.Generic;
using System.Text.Json;
using Avalonia.Controls;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using ClosedXML.Excel;
using NPOI.XWPF.UserModel;
using NPOI.OpenXmlFormats.Wordprocessing;
using System.Linq;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Markdig.Extensions.Tables;
using EconomicEvaluation.Client.Helpers;

namespace EconomicEvaluation.Client.Services
{
    internal class ExportService
    {
            public async Task ExportServiceData(TopLevel? topLevel, string projectJson, string exportType, string? suggestedBaseName = null)
            {
                using JsonDocument projectDoc = JsonDocument.Parse(projectJson);
                JsonElement projectRoot = projectDoc.RootElement;

                JsonElement resultRoot;
                if (projectRoot.TryGetProperty("项目结果", out JsonElement projectResult))
                {
                    resultRoot = projectResult;
                }
                else
                {
                    resultRoot = projectRoot;
                }

                Dictionary<string, string> typeToNodeName = new Dictionary<string, string>
                {
                    { "EconomicTable", "经济分析表" },
                    { "EconomicIndicator", "经济指标" },
                    { "SensitivityTable", "敏感性分析" },
                    { "DocumentMd", "文档" },
                    { "DocumentWord", "文档" }
                };

                if (!typeToNodeName.TryGetValue(exportType, out string nodeName))
                {
                    nodeName = exportType;
                }

                var suggested = (suggestedBaseName ?? "").Trim();
                if (string.IsNullOrWhiteSpace(suggested))
                    suggested = "导出";

                var canSavePicker = topLevel?.StorageProvider is not null && topLevel.StorageProvider.CanSave;

                switch (exportType)
                {
                    case "EconomicTable":
                        {
                            if (!resultRoot.TryGetProperty(nodeName, out JsonElement dataElement))
                            {
                                throw new Exception($"JSON格式错误：未找到【{nodeName}】数据节点");
                            }
                            var downloadFileName = $"{suggested}-经济表格.xlsx";
                            var file = await ShowSaveFileDialogAsync(topLevel, $"{suggested}-经济表格", ".xlsx");
                            if (file is null && canSavePicker)
                                return;
                            var data = JsonSerializer.Serialize(dataElement, new JsonSerializerOptions
                            {
                                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                            });
                            await ExportEconomicTableDataAsync(data, file, downloadFileName).ConfigureAwait(true);
                        }
                        break;
                    case "EconomicIndicator":
                        {
                            if (!resultRoot.TryGetProperty(nodeName, out JsonElement dataElement))
                            {
                                throw new Exception($"JSON格式错误：未找到【{nodeName}】数据节点");
                            }
                            var downloadFileName = $"{suggested}-经济指标.xlsx";
                            var file = await ShowSaveFileDialogAsync(topLevel, $"{suggested}-经济指标", ".xlsx");
                            if (file is null && canSavePicker)
                                return;
                            var data = JsonSerializer.Serialize(dataElement, new JsonSerializerOptions
                            {
                                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                            });
                            await ExportEconomicIndicatorDataAsync(data, file, downloadFileName).ConfigureAwait(true);
                        }
                        break;
                    case "SensitivityTable":
                        {
                            if (!resultRoot.TryGetProperty(nodeName, out JsonElement dataElement))
                            {
                                throw new Exception($"JSON格式错误：未找到【{nodeName}】数据节点");
                            }
                            var downloadFileName = $"{suggested}-敏感性表格.xlsx";
                            var file = await ShowSaveFileDialogAsync(topLevel, $"{suggested}-敏感性表格", ".xlsx");
                            if (file is null && canSavePicker)
                                return;
                            var data = JsonSerializer.Serialize(dataElement, new JsonSerializerOptions
                            {
                                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                            });
                            await ExportSensitivityTableDataAsync(data, file, downloadFileName).ConfigureAwait(true);
                        }
                        break;
                    case "DocumentMd":
                        {
                            var downloadFileName = $"{suggested}-项目文档.md";
                            var file = await ShowSaveFileDialogAsync(topLevel, $"{suggested}-项目文档", ".md");
                            if (file is null && canSavePicker)
                                return;
                            var md = GetDocumentMarkdown(projectRoot, resultRoot, nodeName);
                            await ExportDocumentMdDataAsync(md, file, downloadFileName).ConfigureAwait(true);
                        }
                        break;
                    case "DocumentWord":
                        {
                            var downloadFileName = $"{suggested}-项目文档.docx";
                            var file = await ShowSaveFileDialogAsync(topLevel, $"{suggested}-项目文档", ".docx");
                            if (file is null && canSavePicker)
                                return;
                            var md = GetDocumentMarkdown(projectRoot, resultRoot, nodeName);
                            await ExportDocumentWordDataAsync(md, file, downloadFileName).ConfigureAwait(true);
                        }
                        break;
                    default:
                        throw new ArgumentException($"未知导出类型：{exportType}");
                }
            }

            private static string GetDocumentMarkdown(JsonElement projectRoot, JsonElement resultRoot, string nodeName)
            {
                if (projectRoot.TryGetProperty("项目结果", out var projectResult)
                    && projectResult.ValueKind == JsonValueKind.Object
                    && projectResult.TryGetProperty(nodeName, out var docElement))
                {
                    return ExtractMarkdown(docElement);
                }

                if (resultRoot.ValueKind == JsonValueKind.Object && resultRoot.TryGetProperty(nodeName, out var docElement2))
                {
                    return ExtractMarkdown(docElement2);
                }

                if (projectRoot.ValueKind == JsonValueKind.Object && projectRoot.TryGetProperty(nodeName, out var docElement3))
                {
                    return ExtractMarkdown(docElement3);
                }

                throw new Exception($"JSON格式错误：未找到【{nodeName}】数据节点");
            }

            private static string ExtractMarkdown(JsonElement element)
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.String:
                        return element.GetString() ?? "";
                    case JsonValueKind.Null:
                    case JsonValueKind.Undefined:
                        return "";
                    case JsonValueKind.Object:
                        {
                            foreach (var key in new[] { "markdown", "Markdown", "content", "Content", "正文", "内容", "text", "Text" })
                            {
                                if (element.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                                    return v.GetString() ?? "";
                            }

                            return JsonSerializer.Serialize(element, new JsonSerializerOptions
                            {
                                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                            });
                        }
                    case JsonValueKind.Array:
                        {
                            var parts = new List<string>();
                            foreach (var item in element.EnumerateArray())
                            {
                                if (item.ValueKind == JsonValueKind.String)
                                    parts.Add(item.GetString() ?? "");
                                else
                                    parts.Add(item.ToString() ?? "");
                            }
                            return string.Join("\n", parts);
                        }
                    default:
                        return element.ToString() ?? "";
                }
            }

            private async Task<IStorageFile?> ShowSaveFileDialogAsync(TopLevel? topLevel, string fileNameWithoutExtension, string fileExtension)
            {
                if (topLevel?.StorageProvider is null || !topLevel.StorageProvider.CanSave)
                    return null;

                string fileTypeName = fileExtension.ToLower() switch
                {
                    ".xlsx" => "Excel 文件",
                    ".docx" => "Word 文件",
                    ".json" => "JSON 文件",
                    ".md" => "Markdown 文件",
                    _ => "所有文件"
                };
                string pattern = $"*{fileExtension}";

                var options = new FilePickerSaveOptions
                {
                    Title = "保存项目文件",
                    FileTypeChoices = new[] { new FilePickerFileType(fileTypeName) { Patterns = new[] { pattern } } },
                    SuggestedFileName = $"{fileNameWithoutExtension}{fileExtension}"
                };

                var file = await topLevel.StorageProvider.SaveFilePickerAsync(options).ConfigureAwait(true);

                return file;
            }

            private static async Task ExportEconomicTableDataAsync(string data, IStorageFile? file, string downloadFileName)
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(data);
                    JsonElement economicData = doc.RootElement;

                    using var workbook = new XLWorkbook();
                    var worksheet = workbook.Worksheets.Add("经济分析表");

                    List<string> allYears = new List<string>(); 
                    List<(string 分类, string 子项, Dictionary<string, string> 年份数据)> tableData = new();

                    static string NormalizeCell(string? value)
                    {
                        if (string.IsNullOrWhiteSpace(value))
                            return "";
                        return value.Trim() == "<>" ? "" : value;
                    }

                    foreach (JsonProperty category in economicData.EnumerateObject())
                    {
                        string categoryName = category.Name;
                        JsonElement items = category.Value;

                        foreach (JsonProperty item in items.EnumerateObject())
                        {
                            string itemName = item.Name;
                            JsonElement yearData = item.Value;
                            Dictionary<string, string> yearValues = new Dictionary<string, string>();

                            foreach (JsonProperty year in yearData.EnumerateObject())
                            {
                                string yearName = year.Name;
                                yearValues[yearName] = NormalizeCell(year.Value.GetString());

                                if (!allYears.Contains(yearName)) allYears.Add(yearName);
                            }

                            tableData.Add((categoryName, itemName, yearValues));
                        }
                    }

                    int col = 1;
                    worksheet.Cell(1, col++).Value = "分类";
                    worksheet.Cell(1, col++).Value = "子项";
                    foreach (var year in allYears)
                    {
                        worksheet.Cell(1, col++).Value = year;
                    }

                    // 优化表头样式
                    var headerRange = worksheet.Range(1, 1, 1, col - 1);
                    headerRange.Style.Font.Bold = true;
                    headerRange.Style.Font.FontSize = 12;
                    headerRange.Style.Font.FontColor = XLColor.White;
                    headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E88E5");
                    headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    headerRange.Style.Border.TopBorder = XLBorderStyleValues.Medium;
                    headerRange.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                    headerRange.Style.Border.LeftBorder = XLBorderStyleValues.Medium;
                    headerRange.Style.Border.RightBorder = XLBorderStyleValues.Medium;
                    worksheet.Row(1).Height = 30;

                    // 写入数据并优化数据样式
                    int row = 2;
                    foreach (var rowData in tableData)
                    {
                        col = 1;
                        worksheet.Cell(row, col++).Value = rowData.分类;
                        worksheet.Cell(row, col++).Value = rowData.子项;
                        foreach (var year in allYears)
                        {
                            worksheet.Cell(row, col++).Value = rowData.年份数据.TryGetValue(year, out var v) ? NormalizeCell(v) : "";
                        }
                        
                        // 隔行变色
                        var rowRange = worksheet.Range(row, 1, row, 2 + allYears.Count);
                        if (row % 2 == 0)
                        {
                            rowRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#F5F9FF");
                        }
                        else
                        {
                            rowRange.Style.Fill.BackgroundColor = XLColor.White;
                        }
                        
                        row++;
                    }

                    // 优化数据区域样式
                    var dataRange = worksheet.Range(2, 1, row - 1, 2 + allYears.Count);
                    dataRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    dataRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    dataRange.Style.Font.FontSize = 10;
                    dataRange.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                    dataRange.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                    dataRange.Style.Border.LeftBorder = XLBorderStyleValues.Thin;
                    dataRange.Style.Border.RightBorder = XLBorderStyleValues.Thin;

                    // 优化列宽自适应并设置最小宽度
                    worksheet.Columns().AdjustToContents();
                    worksheet.Column(1).Width = Math.Max(worksheet.Column(1).Width, 15);
                    worksheet.Column(2).Width = Math.Max(worksheet.Column(2).Width, 22);
                    
                    for (int c = 3; c <= 2 + allYears.Count; c++)
                    {
                        worksheet.Column(c).Width = Math.Max(worksheet.Column(c).Width, 10);
                    }

                    worksheet.SheetView.Freeze(1, 2);

                    await WriteWorkbookAsync(workbook, file, downloadFileName).ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    throw new Exception($"经济分析表导出失败：{ex.Message}");
                }
            }

            private static async Task ExportEconomicIndicatorDataAsync(string data, IStorageFile? file, string downloadFileName)
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(data);
                    JsonElement root = doc.RootElement;

                    using var workbook = new XLWorkbook();
                    var worksheet = workbook.Worksheets.Add("经济指标报表");

                    worksheet.Cell(1, 1).Value = "指标名称";
                    worksheet.Cell(1, 2).Value = "指标值";

                    // 优化表头样式
                    var headerRange = worksheet.Range(1, 1, 1, 2);
                    headerRange.Style.Font.Bold = true;
                    headerRange.Style.Font.FontSize = 12;
                    headerRange.Style.Font.FontColor = XLColor.White;
                    headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#43A047");
                    headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    headerRange.Style.Border.TopBorder = XLBorderStyleValues.Medium;
                    headerRange.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                    headerRange.Style.Border.LeftBorder = XLBorderStyleValues.Medium;
                    headerRange.Style.Border.RightBorder = XLBorderStyleValues.Medium;
                    worksheet.Row(1).Height = 30;

                    int row = 2;
                    if (root.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty prop in root.EnumerateObject())
                        {
                            string indicatorName = prop.Name;
                            string value = prop.Value.ToString();
                            string unit = "";
                            
                            if (indicatorName.Contains("净现值") || indicatorName.Contains("投资") || indicatorName.Contains("费用") || indicatorName.Contains("效益"))
                            {
                                unit = "万元";
                            }
                            else if (indicatorName.Contains("回收期"))
                            {
                                unit = "年";
                            }
                            else if (indicatorName.Contains("收益率") || indicatorName.Contains("IRR"))
                            {
                                unit = "%";
                            }
                            else if (indicatorName.Contains("效费比"))
                            {
                                unit = "";
                            }
                            
                            string displayValue = string.IsNullOrEmpty(unit) ? value : $"{value}{unit}";
                            
                            worksheet.Cell(row, 1).Value = indicatorName;
                            worksheet.Cell(row, 2).Value = displayValue;
                            
                            // 隔行变色
                            if (row % 2 == 0)
                            {
                                worksheet.Range(row, 1, row, 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F5E9");
                            }
                            else
                            {
                                worksheet.Range(row, 1, row, 2).Style.Fill.BackgroundColor = XLColor.White;
                            }
                            
                            row++;
                        }
                    }

                    // 优化数据区域样式
                    var dataRange = worksheet.Range(2, 1, row - 1, 2);
                    dataRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    dataRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    dataRange.Style.Font.FontSize = 10;
                    dataRange.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                    dataRange.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                    dataRange.Style.Border.LeftBorder = XLBorderStyleValues.Thin;
                    dataRange.Style.Border.RightBorder = XLBorderStyleValues.Thin;

                    // 优化列宽
                    worksheet.Columns().AdjustToContents();
                    worksheet.Column(1).Width = Math.Max(worksheet.Column(1).Width, 20);
                    worksheet.Column(2).Width = Math.Max(worksheet.Column(2).Width, 15);

                    worksheet.SheetView.Freeze(1, 1);
                    worksheet.Row(1).Height = 30;

                    await WriteWorkbookAsync(workbook, file, downloadFileName).ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    throw new Exception($"导出失败：{ex.Message}");
                }
            }

            private static async Task ExportSensitivityTableDataAsync(string data, IStorageFile? file, string downloadFileName)
            {
                try
                {
                    using JsonDocument doc = JsonDocument.Parse(data);
                    JsonElement sensitivityData = doc.RootElement;

                    using var workbook = new XLWorkbook();

                    List<string> benefitList = new List<string>();
                    List<string> costList = new List<string>();
                    Dictionary<string, Dictionary<string, (string npv, string payback, string irr, string ratio)>> dataMatrix = new Dictionary<string, Dictionary<string, (string npv, string payback, string irr, string ratio)>>();

                    static string NormalizeCell(string? value)
                    {
                        if (string.IsNullOrWhiteSpace(value))
                            return "";
                        return value.Trim() == "<>" ? "" : value;
                    }

                    foreach (JsonProperty benefitNode in sensitivityData.EnumerateObject())
                    {
                        string benefit = benefitNode.Name;
                        benefitList.Add(benefit);
                        dataMatrix[benefit] = new Dictionary<string, (string, string, string, string)>();

                        foreach (JsonProperty costNode in benefitNode.Value.EnumerateObject())
                        {
                            string cost = costNode.Name;
                            if (!costList.Contains(cost))
                            {
                                costList.Add(cost);
                            }

                            JsonElement indicatorData = costNode.Value;
                            
                            string npv = "";
                            string payback = "";
                            string irr = "";
                            string ratio = "";
                            
                            if (indicatorData.ValueKind == JsonValueKind.Object)
                            {
                                foreach (JsonProperty prop in indicatorData.EnumerateObject())
                                {
                                    string propName = prop.Name;
                                    string propValue = NormalizeCell(prop.Value.ToString());
                                    
                                    if (propName.Contains("净现值") || propName.Contains("NPV") || propName.Contains("现值"))
                                    {
                                        npv = propValue;
                                    }
                                    else if (propName.Contains("回收期") || propName.Contains("Payback") || propName.Contains("回收"))
                                    {
                                        payback = propValue;
                                    }
                                    else if (propName.Contains("收益率") || propName.Contains("IRR") || propName.Contains("irr") || propName.Contains("收益"))
                                    {
                                        irr = propValue;
                                    }
                                    else if (propName.Contains("效费比") || propName.Contains("Ratio") || propName.Contains("效费"))
                                    {
                                        ratio = propValue;
                                    }
                                }
                            }
                            
                            dataMatrix[benefit][cost] = (npv, payback, irr, ratio);
                        }
                    }

                    var worksheet = workbook.Worksheets.Add("敏感性分析矩阵");

                    int row = 1;
                    int col = 1;

                    worksheet.Cell(row, col).Value = "效益\\费用";
                    foreach (string cost in costList)
                    {
                        worksheet.Cell(row, ++col).Value = cost;
                    }

                    var headerRange = worksheet.Range(1, 1, 1, costList.Count + 1);
                    headerRange.Style.Font.Bold = true;
                    headerRange.Style.Font.FontSize = 11;
                    headerRange.Style.Font.FontColor = XLColor.White;
                    headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#FF7043");
                    headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    headerRange.Style.Border.TopBorder = XLBorderStyleValues.Medium;
                    headerRange.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                    headerRange.Style.Border.LeftBorder = XLBorderStyleValues.Medium;
                    headerRange.Style.Border.RightBorder = XLBorderStyleValues.Medium;
                    worksheet.Row(1).Height = 28;

                    row = 2;
                    foreach (string benefit in benefitList)
                    {
                        col = 1;
                        worksheet.Cell(row, col).Value = benefit;

                        var rowHeaderCell = worksheet.Cell(row, col);
                        rowHeaderCell.Style.Font.Bold = true;
                        rowHeaderCell.Style.Font.FontSize = 10;
                        rowHeaderCell.Style.Fill.BackgroundColor = XLColor.FromHtml("#FF7043");
                        rowHeaderCell.Style.Font.FontColor = XLColor.White;
                        rowHeaderCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        rowHeaderCell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                        rowHeaderCell.Style.Border.TopBorder = XLBorderStyleValues.Medium;
                        rowHeaderCell.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                        rowHeaderCell.Style.Border.LeftBorder = XLBorderStyleValues.Medium;
                        rowHeaderCell.Style.Border.RightBorder = XLBorderStyleValues.Medium;

                        foreach (string cost in costList)
                        {
                            col++;
                            string cellValue = "";
                            if (dataMatrix.ContainsKey(benefit) && dataMatrix[benefit].ContainsKey(cost))
                            {
                                var indicators = dataMatrix[benefit][cost];
                                cellValue = $"净现值: {indicators.npv}万元\n回收期: {indicators.payback}年\n收益率: {indicators.irr}%\n效费比: {indicators.ratio}";
                            }
                            var cell = worksheet.Cell(row, col);
                            cell.Value = cellValue;
                            cell.Style.Alignment.WrapText = true;
                        }

                        var dataRowRange = worksheet.Range(row, 2, row, costList.Count + 1);
                        dataRowRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        dataRowRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                        dataRowRange.Style.Font.FontSize = 9;
                        dataRowRange.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                        dataRowRange.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                        dataRowRange.Style.Border.LeftBorder = XLBorderStyleValues.Thin;
                        dataRowRange.Style.Border.RightBorder = XLBorderStyleValues.Thin;

                        if (row % 2 == 0)
                        {
                            dataRowRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF3E0");
                        }
                        else
                        {
                            dataRowRange.Style.Fill.BackgroundColor = XLColor.White;
                        }

                        worksheet.Row(row).Height = 60;
                        row++;
                    }

                    worksheet.Columns().AdjustToContents();
                    worksheet.Column(1).Width = Math.Max(worksheet.Column(1).Width, 14);
                    for (int c = 2; c <= costList.Count + 1; c++)
                    {
                        worksheet.Column(c).Width = Math.Max(worksheet.Column(c).Width, 18);
                    }

                    worksheet.SheetView.Freeze(1, 1);

                    await WriteWorkbookAsync(workbook, file, downloadFileName).ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    throw new Exception($"敏感性分析Excel导出失败：{ex.Message}");
                }
            }

            private static async Task ExportDocumentMdDataAsync(string markdown, IStorageFile? file, string downloadFileName)
            {
                try
                {
                    if (file is null)
                    {
                        if (OperatingSystem.IsBrowser())
                            BrowserDownloadInterop.DownloadText(downloadFileName, markdown ?? "", "text/markdown;charset=utf-8");
                        return;
                    }

                    await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
                    if (stream.CanSeek)
                    {
                        stream.Position = 0;
                        stream.SetLength(0);
                    }
                    await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true);
                    await writer.WriteAsync(markdown ?? "").ConfigureAwait(true);
                    await writer.FlushAsync().ConfigureAwait(true);
                    await stream.FlushAsync().ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    throw new Exception($"MD导出失败：{ex.Message}", ex);
                }
            }

            private static async Task ExportDocumentWordDataAsync(string markdown, IStorageFile? file, string downloadFileName)
            {
                try
                {
                    var pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();
                    var normalized = NormalizeMarkdownForWord(markdown ?? "");
                    var document = Markdown.Parse(normalized, pipeline);

                    using var docx = new XWPFDocument();
                    ConfigureWordDocument(docx);
                    foreach (var block in document)
                    {
                        AppendBlock(docx, block, listLevel: 0, isOrderedList: false);
                    }

                    if (file is null)
                    {
                        if (OperatingSystem.IsBrowser())
                        {
                            using var ms = new MemoryStream();
                            docx.Write(ms);
                            BrowserDownloadInterop.DownloadBytes(downloadFileName, ms.ToArray(), "application/vnd.openxmlformats-officedocument.wordprocessingml.document");
                        }
                        return;
                    }

                    await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
                    if (stream.CanSeek)
                    {
                        stream.Position = 0;
                        stream.SetLength(0);
                    }
                    docx.Write(stream);
                }
                catch (Exception ex)
                {
                    throw new Exception($"Word导出失败：{ex.Message}", ex);
                }
            }

            private static string NormalizeMarkdownForWord(string markdown)
            {
                if (string.IsNullOrEmpty(markdown))
                    return "";

                var normalized = markdown.Replace("\r\n", "\n").Replace("\r", "\n");
                var lines = normalized.Split('\n');
                var inFence = false;
                var fenceChar = '\0';

                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i] ?? "";
                    var trimmedStart = line.TrimStart(' ', '\t');
                    if (trimmedStart.StartsWith("```", StringComparison.Ordinal) || trimmedStart.StartsWith("~~~", StringComparison.Ordinal))
                    {
                        if (!inFence)
                        {
                            inFence = true;
                            fenceChar = trimmedStart.Length > 0 ? trimmedStart[0] : '\0';
                        }
                        else if (fenceChar != '\0' && trimmedStart.Length > 0 && trimmedStart[0] == fenceChar)
                        {
                            inFence = false;
                            fenceChar = '\0';
                        }
                        continue;
                    }

                    if (inFence)
                        continue;

                    var leadSpaces = 0;
                    while (leadSpaces < line.Length && line[leadSpaces] == ' ')
                        leadSpaces++;

                    if (leadSpaces > 3)
                        continue;

                    var idx = leadSpaces;
                    var hashCount = 0;
                    while (idx < line.Length && line[idx] == '#' && hashCount < 6)
                    {
                        hashCount++;
                        idx++;
                    }

                    if (hashCount == 0 || idx >= line.Length)
                        continue;

                    var ch = line[idx];
                    if (ch != ' ' && ch != '\t')
                    {
                        lines[i] = line.Insert(idx, " ");
                    }
                }

                return string.Join("\n", lines);
            }

            private static void ConfigureWordDocument(XWPFDocument docx)
            {
                var body = docx.Document.body;
                var sectPr = body.sectPr ?? body.AddNewSectPr();

                var pgSz = sectPr.pgSz ?? sectPr.AddNewPgSz();
                pgSz.w = 11906U;
                pgSz.h = 16838U;
                pgSz.orient = ST_PageOrientation.portrait;

                var pgMar = sectPr.pgMar ?? new CT_PageMar();
                sectPr.pgMar = pgMar;
                pgMar.top = 1440;
                pgMar.bottom = 1440;
                pgMar.left = 1440U;
                pgMar.right = 1440U;
                pgMar.header = 720U;
                pgMar.footer = 720U;
                pgMar.gutter = 0U;
            }

            private static void AppendBlock(XWPFDocument docx, Block block, int listLevel, bool isOrderedList)
            {
                switch (block)
                {
                    case HeadingBlock heading:
                        {
                            var p = docx.CreateParagraph();
                            ConfigureHeadingParagraph(p, heading.Level);
                            if (heading.Inline != null)
                                AppendInlines(p, heading.Inline, GetHeadingInlineStyle(heading.Level));
                            else
                                p.CreateRun().SetText("");
                        }
                        break;
                    case ParagraphBlock paragraph:
                        {
                            var p = docx.CreateParagraph();
                            ConfigureNormalParagraph(p, listLevel, isListItem: listLevel > 0);
                            if (paragraph.Inline != null)
                                AppendInlines(p, paragraph.Inline, new InlineStyle());
                            else
                                p.CreateRun().SetText("");
                        }
                        break;
                    case QuoteBlock quote:
                        {
                            foreach (var child in quote)
                            {
                                if (child is Block childBlock)
                                {
                                    AppendBlock(docx, childBlock, listLevel, isOrderedList);
                                    var last = docx.Paragraphs.LastOrDefault();
                                    if (last != null)
                                    {
                                        ConfigureQuoteParagraph(last);
                                        foreach (var run in last.Runs)
                                            run.IsItalic = true;
                                    }
                                }
                            }
                        }
                        break;
                    case ListBlock list:
                        {
                            var ordered = list.IsOrdered;
                            var number = int.TryParse(list.OrderedStart, out var start) ? start : 1;
                            foreach (var item in list)
                            {
                                if (item is not ListItemBlock listItem)
                                    continue;

                                var itemIndex = number;
                                number++;

                                var isFirstParagraph = true;
                                foreach (var child in listItem)
                                {
                                    if (child is ParagraphBlock pb)
                                    {
                                        var p = docx.CreateParagraph();
                                        ConfigureListParagraph(p, listLevel + 1);
                                        if (isFirstParagraph)
                                        {
                                            var prefix = ordered ? $"{itemIndex}. " : "• ";
                                            var prefixRun = p.CreateRun();
                                            ApplyStyle(prefixRun, new InlineStyle());
                                            prefixRun.SetText(prefix);
                                            isFirstParagraph = false;
                                        }

                                        if (pb.Inline != null)
                                            AppendInlines(p, pb.Inline, new InlineStyle());
                                        else
                                            p.CreateRun().SetText("");
                                    }
                                    else if (child is Block childBlock)
                                    {
                                        AppendBlock(docx, childBlock, listLevel + 1, ordered);
                                    }
                                }
                            }
                        }
                        break;
                    case Markdig.Extensions.Tables.Table table:
                        {
                            AppendTable(docx, table);
                            var p = docx.CreateParagraph();
                            ConfigureNormalParagraph(p, listLevel: 0, isListItem: false);
                        }
                        break;
                    case HtmlBlock html:
                        {
                            var p = docx.CreateParagraph();
                            ConfigureNormalParagraph(p, listLevel: 0, isListItem: false);
                            var text = ExtractHtmlBlockText(html.Lines.ToString());
                            SetParagraphTextWithBreaks(p, text);
                        }
                        break;
                    case LinkReferenceDefinitionGroup:
                        break;
                    case FencedCodeBlock fencedCode:
                        {
                            AppendCodeBlock(docx, fencedCode);
                        }
                        break;
                    case CodeBlock code:
                        {
                            AppendCodeBlock(docx, code);
                        }
                        break;
                    case ThematicBreakBlock:
                        {
                            docx.CreateParagraph();
                        }
                        break;
                    default:
                        {
                            var p = docx.CreateParagraph();
                            ConfigureNormalParagraph(p, listLevel: 0, isListItem: false);
                            p.CreateRun().SetText(block.ToString() ?? "");
                        }
                        break;
                }
            }

            private static InlineStyle GetHeadingInlineStyle(int level)
            {
                var fontSize = level switch
                {
                    1 => 20,
                    2 => 16,
                    3 => 14,
                    4 => 12,
                    _ => 11
                };
                return new InlineStyle(FontSize: fontSize, Bold: true);
            }

            private static void ConfigureHeadingParagraph(XWPFParagraph paragraph, int level)
            {
                level = Math.Clamp(level, 1, 6);
                paragraph.Alignment = level == 1 ? ParagraphAlignment.CENTER : ParagraphAlignment.LEFT;
                SetParagraphSpacing(paragraph, before: level == 1 ? 240 : 200, after: 160, line: 360);
                SetParagraphIndent(paragraph, left: 0, firstLine: 0, hanging: 0);
            }

            private static void ConfigureNormalParagraph(XWPFParagraph paragraph, int listLevel, bool isListItem)
            {
                paragraph.Alignment = ParagraphAlignment.BOTH;
                SetParagraphSpacing(paragraph, before: 0, after: 120, line: 360);
                if (isListItem)
                {
                    SetParagraphIndent(paragraph, left: 360 * listLevel, firstLine: 0, hanging: 360);
                }
                else
                {
                    SetParagraphIndent(paragraph, left: 0, firstLine: 420, hanging: 0);
                }
            }

            private static void ConfigureListParagraph(XWPFParagraph paragraph, int listLevel)
            {
                paragraph.Alignment = ParagraphAlignment.LEFT;
                SetParagraphSpacing(paragraph, before: 0, after: 80, line: 360);
                SetParagraphIndent(paragraph, left: 360 * listLevel, firstLine: 0, hanging: 360);
            }

            private static void ConfigureQuoteParagraph(XWPFParagraph paragraph)
            {
                paragraph.Alignment = ParagraphAlignment.BOTH;
                SetParagraphSpacing(paragraph, before: 0, after: 120, line: 360);
                SetParagraphIndent(paragraph, left: Math.Max(720, paragraph.IndentationLeft), firstLine: 0, hanging: 0);
            }

            private static void SetParagraphSpacing(XWPFParagraph paragraph, int before, int after, int line)
            {
                var pPr = paragraph.GetCTP().pPr ?? paragraph.GetCTP().AddNewPPr();
                var spacing = pPr.spacing ?? pPr.AddNewSpacing();
                spacing.before = (ulong)before;
                spacing.after = (ulong)after;
                spacing.line = line.ToString();
                spacing.lineRule = ST_LineSpacingRule.auto;
            }

            private static void SetParagraphIndent(XWPFParagraph paragraph, int left, int firstLine, int hanging)
            {
                var pPr = paragraph.GetCTP().pPr ?? paragraph.GetCTP().AddNewPPr();
                var ind = pPr.ind ?? pPr.AddNewInd();
                ind.left = left.ToString();
                ind.firstLine = firstLine;
                ind.hanging = (ulong)hanging;
            }

            private static string ExtractHtmlBlockText(string html)
            {
                if (string.IsNullOrEmpty(html))
                    return "";

                var normalized = html.Replace("\r\n", "\n").Replace("\r", "\n");
                var sb = new StringBuilder(normalized.Length);
                var inTag = false;

                for (var i = 0; i < normalized.Length; i++)
                {
                    var ch = normalized[i];
                    if (ch == '<')
                    {
                        var span = normalized.AsSpan(i);
                        if (span.StartsWith("<br", StringComparison.OrdinalIgnoreCase))
                            sb.Append('\n');
                        else if (span.StartsWith("<p", StringComparison.OrdinalIgnoreCase) || span.StartsWith("</p", StringComparison.OrdinalIgnoreCase))
                            sb.Append('\n');

                        inTag = true;
                        continue;
                    }

                    if (ch == '>' && inTag)
                    {
                        inTag = false;
                        continue;
                    }

                    if (!inTag)
                        sb.Append(ch);
                }

                return sb.ToString().Trim();
            }

            private static void AppendCodeBlock(XWPFDocument docx, LeafBlock codeBlock)
            {
                var p = docx.CreateParagraph();
                p.Alignment = ParagraphAlignment.LEFT;
                SetParagraphSpacing(p, before: 0, after: 120, line: 300);
                SetParagraphIndent(p, left: 0, firstLine: 0, hanging: 0);
                var pPr = p.GetCTP().pPr ?? p.GetCTP().AddNewPPr();
                var shd = pPr.shd ?? pPr.AddNewShd();
                shd.val = ST_Shd.clear;
                shd.color = "auto";
                shd.fill = "F7F7F7";

                var text = codeBlock.Lines.ToString();
                SetParagraphTextWithBreaks(p, text ?? "", r =>
                {
                    r.FontFamily = "Consolas";
                    r.FontSize = 10;
                });
            }

            private static void AppendTable(XWPFDocument docx, Markdig.Extensions.Tables.Table table)
            {
                var rows = table.OfType<TableRow>().ToList();
                if (rows.Count == 0)
                {
                    docx.CreateParagraph();
                    return;
                }

                var firstRowCells = rows[0].OfType<TableCell>().ToList();
                var colCount = Math.Max(1, firstRowCells.Count);

                var t = docx.CreateTable(rows.Count, colCount);
                ApplyTableStyle(t);
                var colWidths = GetDefaultTableColumnWidths(colCount);
                for (var r = 0; r < rows.Count; r++)
                {
                    var row = rows[r];
                    var cells = row.OfType<TableCell>().ToList();

                    for (var c = 0; c < colCount; c++)
                    {
                        var cell = t.GetRow(r).GetCell(c);
                        ApplyTableCellStyle(cell, isHeader: row.IsHeader);
                        SetCellWidth(cell, colWidths[c]);
                        if (!row.IsHeader && c == 0)
                            cell.SetColor("F7F7F7");
                        while (cell.Paragraphs.Count > 0)
                            cell.RemoveParagraph(0);
                        var cellParagraph = cell.AddParagraph();
                        cellParagraph.SpacingAfter = 0;
                        cellParagraph.SpacingBefore = 0;
                        cellParagraph.Alignment = row.IsHeader || c == 0 ? ParagraphAlignment.CENTER : ParagraphAlignment.LEFT;

                        var baseStyle = new InlineStyle(FontSize: 10, Bold: row.IsHeader || c == 0);
                        if (c < cells.Count)
                            AppendTableCellContent(cellParagraph, cells[c], baseStyle);
                        else
                            cellParagraph.CreateRun().SetText("");
                    }
                }
            }

            private static int[] GetDefaultTableColumnWidths(int colCount)
            {
                if (colCount <= 1)
                    return new[] { 9000 };

                var total = 9000;
                var first = 1600;
                var rest = Math.Max(1, colCount - 1);
                var each = (total - first) / rest;
                var widths = new int[colCount];
                widths[0] = first;
                for (var i = 1; i < colCount; i++)
                    widths[i] = each;

                var sum = widths.Sum();
                widths[colCount - 1] += total - sum;
                return widths;
            }

            private static void SetCellWidth(XWPFTableCell cell, int widthDxa)
            {
                var tcPr = cell.GetCTTc().IsSetTcPr() ? cell.GetCTTc().tcPr : cell.GetCTTc().AddNewTcPr();
                var tcW = tcPr.tcW ?? tcPr.AddNewTcW();
                tcW.type = ST_TblWidth.dxa;
                tcW.w = widthDxa.ToString();
            }

            private static void AppendTableCellContent(XWPFParagraph paragraph, TableCell cell, InlineStyle style)
            {
                var children = cell.OfType<Block>().ToList();
                if (children.Count == 0)
                {
                    paragraph.CreateRun().SetText(cell.ToString() ?? "");
                    return;
                }

                var first = true;
                foreach (var child in children)
                {
                    if (!first)
                    {
                        var r = paragraph.CreateRun();
                        ApplyStyle(r, style);
                        r.AddBreak();
                    }
                    first = false;

                    if (child is ParagraphBlock pb)
                    {
                        if (pb.Inline != null)
                        {
                            AppendInlines(paragraph, pb.Inline, style);
                            continue;
                        }
                        var r2 = paragraph.CreateRun();
                        ApplyStyle(r2, style);
                        r2.SetText("");
                        continue;
                    }

                    var fallback = child.ToString() ?? "";
                    SetParagraphTextWithBreaks(paragraph, fallback, r3 => ApplyStyle(r3, style));
                }
            }

            private static void ApplyTableStyle(XWPFTable table)
            {
                table.Width = 9000;
                var ctTbl = table.GetCTTbl();
                var tblPr = ctTbl.tblPr ?? ctTbl.AddNewTblPr();
                tblPr.AddNewTblLayout().type = ST_TblLayoutType.autofit;
                var tblW = tblPr.tblW ?? tblPr.AddNewTblW();
                tblW.type = ST_TblWidth.dxa;
                tblW.w = "9000";
                var borders = tblPr.IsSetTblBorders() ? tblPr.tblBorders : tblPr.AddNewTblBorders();

                SetBorder(borders.top ?? borders.AddNewTop(), 6);
                SetBorder(borders.bottom ?? borders.AddNewBottom(), 6);
                SetBorder(borders.left ?? borders.AddNewLeft(), 6);
                SetBorder(borders.right ?? borders.AddNewRight(), 6);
                SetBorder(borders.insideH ?? borders.AddNewInsideH(), 4);
                SetBorder(borders.insideV ?? borders.AddNewInsideV(), 4);

                var cellMar = tblPr.IsSetTblCellMar() ? tblPr.tblCellMar : tblPr.AddNewTblCellMar();
                SetCellMargin(cellMar.top ?? cellMar.AddNewTop(), 80);
                SetCellMargin(cellMar.bottom ?? cellMar.AddNewBottom(), 80);
                SetCellMargin(cellMar.left ?? cellMar.AddNewLeft(), 120);
                SetCellMargin(cellMar.right ?? cellMar.AddNewRight(), 120);
            }

            private static void SetBorder(CT_Border border, ulong size)
            {
                border.val = ST_Border.single;
                border.sz = size;
                border.space = 0;
                border.color = "auto";
            }

            private static void SetCellMargin(CT_TblWidth w, int dxa)
            {
                w.type = ST_TblWidth.dxa;
                w.w = dxa.ToString();
            }

            private static void ApplyTableCellStyle(XWPFTableCell cell, bool isHeader)
            {
                if (isHeader)
                    cell.SetColor("EEF2F6");

                var tcPr = cell.GetCTTc().IsSetTcPr() ? cell.GetCTTc().tcPr : cell.GetCTTc().AddNewTcPr();
                var vAlign = tcPr.vAlign ?? tcPr.AddNewVAlign();
                vAlign.val = ST_VerticalJc.center;
            }

            private static void SetParagraphTextWithBreaks(XWPFParagraph paragraph, string text, Action<XWPFRun>? apply = null)
            {
                var normalized = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
                var parts = normalized.Split('\n');
                var run = paragraph.CreateRun();
                ApplyStyle(run, new InlineStyle());
                apply?.Invoke(run);
                run.SetText(parts.Length > 0 ? (parts[0] ?? "") : "");

                for (var i = 1; i < parts.Length; i++)
                {
                    run.AddBreak();
                    var next = paragraph.CreateRun();
                    ApplyStyle(next, new InlineStyle());
                    apply?.Invoke(next);
                    next.SetText(parts[i] ?? "");
                }
            }

            private static string ExtractTableCellText(TableCell cell)
            {
                var sb = new StringBuilder();
                foreach (var child in cell)
                {
                    switch (child)
                    {
                        case ParagraphBlock paragraph when paragraph.Inline != null:
                            AppendInlineText(sb, paragraph.Inline);
                            break;
                        default:
                            sb.Append(child.ToString());
                            break;
                    }
                    sb.Append('\n');
                }

                return sb.ToString().TrimEnd('\n', '\r');
            }

            private static void AppendInlineText(StringBuilder sb, ContainerInline container)
            {
                var current = container.FirstChild;
                while (current != null)
                {
                    switch (current)
                    {
                        case LiteralInline literal:
                            sb.Append(literal.Content.ToString());
                            break;
                        case LineBreakInline:
                            sb.Append('\n');
                            break;
                        case HtmlInline html:
                            if (!TryAppendHtmlInlineText(sb, html))
                                sb.Append("");
                            break;
                        case CodeInline code:
                            sb.Append(code.Content);
                            break;
                        case LinkInline link:
                            if (link.FirstChild is ContainerInline linkContainer)
                                AppendInlineText(sb, linkContainer);
                            else if (link.FirstChild != null)
                                sb.Append(link.FirstChild.ToString());
                            break;
                        case EmphasisInline emphasis:
                            AppendInlineText(sb, emphasis);
                            break;
                        default:
                            if (current is ContainerInline ci)
                                AppendInlineText(sb, ci);
                            else
                                sb.Append(current.ToString());
                            break;
                    }

                    current = current.NextSibling;
                }
            }

            private static bool TryAppendHtmlInlineText(StringBuilder sb, HtmlInline html)
            {
                var tag = (html.Tag.ToString() ?? "").Trim();
                if (tag.Length == 0)
                    return true;

                if (tag.StartsWith("<br", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append('\n');
                    return true;
                }

                if (tag.StartsWith("<p", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("</p", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append('\n');
                    return true;
                }

                return false;
            }

            private static void AppendInlines(XWPFParagraph paragraph, ContainerInline container, InlineStyle style)
            {
                var current = container.FirstChild;
                while (current != null)
                {
                    switch (current)
                    {
                        case LiteralInline literal:
                            {
                                var run = paragraph.CreateRun();
                                ApplyStyle(run, style);
                                run.SetText(literal.Content.ToString());
                            }
                            break;
                        case LineBreakInline:
                            {
                                var run = paragraph.CreateRun();
                                ApplyStyle(run, style);
                                run.AddBreak();
                            }
                            break;
                        case HtmlInline html:
                            if (TryGetHtmlInlineBreak(html, out var breakCount))
                            {
                                for (var i = 0; i < breakCount; i++)
                                {
                                    var run = paragraph.CreateRun();
                                    ApplyStyle(run, style);
                                    run.AddBreak();
                                }
                            }
                            break;
                        case CodeInline code:
                            {
                                var run = paragraph.CreateRun();
                                ApplyStyle(run, style);
                                run.FontFamily = "Consolas";
                                run.FontSize = 10;
                                run.SetText(code.Content);
                            }
                            break;
                        case EmphasisInline emphasis:
                            {
                                var next = style with
                                {
                                    Bold = style.Bold || emphasis.DelimiterCount >= 2,
                                    Italic = style.Italic || emphasis.DelimiterCount == 1
                                };
                                AppendInlines(paragraph, emphasis, next);
                            }
                            break;
                        case LinkInline link:
                            {
                                if (link.IsImage)
                                {
                                    if (link.FirstChild is ContainerInline linkContainer)
                                        AppendInlines(paragraph, linkContainer, style);
                                    break;
                                }

                                var linkStyle = style with { Underline = true, Color = "0563C1" };
                                if (link.FirstChild is ContainerInline linkContainer2)
                                {
                                    AppendInlines(paragraph, linkContainer2, linkStyle);
                                }
                                else
                                {
                                    var run = paragraph.CreateRun();
                                    ApplyStyle(run, linkStyle);
                                    run.SetText(link.Url ?? "");
                                }
                            }
                            break;
                        default:
                            if (current is ContainerInline ci)
                            {
                                AppendInlines(paragraph, ci, style);
                            }
                            else
                            {
                                var run = paragraph.CreateRun();
                                ApplyStyle(run, style);
                                run.SetText(current.ToString() ?? "");
                            }
                            break;
                    }

                    current = current.NextSibling;
                }
            }

            private static bool TryGetHtmlInlineBreak(HtmlInline html, out int breakCount)
            {
                breakCount = 0;
                var tag = (html.Tag.ToString() ?? "").Trim();
                if (tag.Length == 0)
                    return true;

                if (tag.StartsWith("<br", StringComparison.OrdinalIgnoreCase))
                {
                    breakCount = 1;
                    return true;
                }

                if (tag.StartsWith("<p", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("</p", StringComparison.OrdinalIgnoreCase))
                {
                    breakCount = 1;
                    return true;
                }

                return false;
            }

            private static void ApplyStyle(XWPFRun run, InlineStyle style)
            {
                run.FontFamily = style.FontFamily;
                run.FontSize = style.FontSize;
                run.IsBold = style.Bold;
                run.IsItalic = style.Italic;
                run.Underline = style.Underline ? UnderlinePatterns.Single : UnderlinePatterns.None;
                if (!string.IsNullOrWhiteSpace(style.Color))
                    run.SetColor(style.Color);
            }

            private readonly record struct InlineStyle(string FontFamily = "微软雅黑", int FontSize = 11, bool Bold = false, bool Italic = false, bool Underline = false, string? Color = null);

            private static async Task WriteWorkbookAsync(XLWorkbook workbook, IStorageFile? file, string downloadFileName)
            {
                if (file is null)
                {
                    if (OperatingSystem.IsBrowser())
                    {
                        using var downloadStream = new MemoryStream();
                        workbook.SaveAs(downloadStream);
                        BrowserDownloadInterop.DownloadBytes(downloadFileName, downloadStream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
                    }
                    return;
                }

                await using var target = await file.OpenWriteAsync().ConfigureAwait(true);
                if (target.CanSeek)
                {
                    target.Position = 0;
                    target.SetLength(0);
                }

                using var ms = new MemoryStream();
                workbook.SaveAs(ms);
                ms.Position = 0;
                await ms.CopyToAsync(target).ConfigureAwait(true);
                await target.FlushAsync().ConfigureAwait(true);
            }
    }
}
