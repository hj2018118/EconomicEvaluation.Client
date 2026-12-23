using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace EconomicEvaluation.Client.Views
{
    /// <summary>
    /// 敏感性分析专用矩阵控件：效益×费用 5×5 矩阵，顶部指标切换（累积净现值 / IRR / 动态回收期 / 效费比），
    /// 单元格只显示当前指标数值并按红绿色阶热力着色，基准格（0%×0%）蓝色描边。
    /// </summary>
    public partial class SensitivityMatrixView : UserControl
    {
        // 变动幅度档位：Display 为表头显示文本，Key 为矩阵数据键前缀（与 RecalculateSensitivity 的 FormatPercent 一致，正数无 + 号）
        private static readonly (string Display, string Key)[] Factors =
        {
            ("-20%", "-20%"),
            ("-10%", "-10%"),
            ("0%", "0%"),
            ("+10%", "10%"),
            ("+20%", "20%")
        };

        // 矩阵指标定义
        private enum MatrixMetric { Npv, Irr, Payback, Bc }

        // HigherIsBetter：数值越大代表优劣方向如何（动态回收期越长越差，为 false）
        private sealed record MetricDef(string Key, string TabLabel, string DisplayName, Func<double, string> Format, bool HigherIsBetter = true);

        private static readonly MetricDef[] MetricDefs =
        {
            new("npv", "累积净现值", "累积净现值（万元）", v => v.ToString("F1", CultureInfo.CurrentCulture)),
            new("irr", "内部收益率 (IRR)", "内部收益率 IRR（%）", v => v.ToString("F2", CultureInfo.CurrentCulture)),
            new("pb", "动态回收期", "动态回收期（年）", v => v.ToString("F1", CultureInfo.CurrentCulture), false),
            new("bc", "效费比", "效费比 B/C", v => v.ToString("F2", CultureInfo.CurrentCulture))
        };

        // 单元格取数委托：(效益变动, 费用变动) -> 该组合的指标值 JSON 节点
        private readonly Func<string, string, JsonObject?> _cellAccessor;

        private MatrixMetric _current = MatrixMetric.Npv;
        // 当前指标解析后的数值矩阵（null 表示该格无数据）
        private double?[,]? _values;

        public SensitivityMatrixView(Func<string, string, JsonObject?> cellAccessor)
        {
            _cellAccessor = cellAccessor ?? throw new ArgumentNullException(nameof(cellAccessor));
            InitializeComponent();
            BuildTabs();
            RenderMatrix();
        }

        private void BuildTabs()
        {
            if (MetricTabs == null)
                return;

            MetricTabs.Children.Clear();
            for (var i = 0; i < MetricDefs.Length; i++)
            {
                var index = i;
                var def = MetricDefs[i];
                var button = new Button
                {
                    Content = def.TabLabel,
                    Tag = def.Key,
                    Padding = new Thickness(14, 7),
                    FontSize = 13,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(8),
                    Foreground = new SolidColorBrush(Color.Parse("#6B7280")),
                    Cursor = new Cursor(StandardCursorType.Hand)
                };
                button.Click += (_, _) => SelectMetric((MatrixMetric)index);
                MetricTabs.Children.Add(button);
            }
            ApplyTabStyles();
        }

        private void SelectMetric(MatrixMetric metric)
        {
            if (_current == metric)
                return;
            _current = metric;
            ApplyTabStyles();
            RenderMatrix();
        }

        // 选中态/未选中态颜色（与 Mm* 主题令牌一致：主色 #2563EB，次级文字 #6B7280）
        private static readonly IBrush ActiveBackgroundBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
        private static readonly IBrush ActiveForegroundBrush = new SolidColorBrush(Color.Parse("#2563EB"));
        private static readonly IBrush InactiveForegroundBrush = new SolidColorBrush(Color.Parse("#6B7280"));

        private void ApplyTabStyles()
        {
            if (MetricTabs == null)
                return;

            for (var i = 0; i < MetricTabs.Children.Count; i++)
            {
                if (MetricTabs.Children[i] is not Button button)
                    continue;
                var isActive = i == (int)_current;
                button.Background = isActive ? ActiveBackgroundBrush : Brushes.Transparent;
                button.Foreground = isActive ? ActiveForegroundBrush : InactiveForegroundBrush;
                button.FontWeight = isActive ? FontWeight.SemiBold : FontWeight.Normal;
            }
        }

        private void RenderMatrix()
        {
            if (MatrixContainer == null || MetricNameText == null)
                return;

            var def = MetricDefs[(int)_current];
            MetricNameText.Text = def.DisplayName;

            // 解析当前指标的数值矩阵
            _values = new double?[Factors.Length, Factors.Length];
            for (var r = 0; r < Factors.Length; r++)
            {
                for (var c = 0; c < Factors.Length; c++)
                {
                    _values[r, c] = ExtractMetricValue(_cellAccessor(Factors[r].Key, Factors[c].Key), _current);
                }
            }

            // 归一化范围
            var present = _values.Cast<double?>().Where(v => v.HasValue).Select(v => v!.Value).ToList();
            double min = present.Count > 0 ? present.Min() : 0;
            double max = present.Count > 0 ? present.Max() : 1;

            MatrixContainer.Children.Clear();

            // 表头行
            MatrixContainer.Children.Add(BuildRow(true, isHeader: true, rowIndex: -1, min, max, def));
            // 数据行
            for (var r = 0; r < Factors.Length; r++)
                MatrixContainer.Children.Add(BuildRow(false, isHeader: false, rowIndex: r, min, max, def));
        }

        private Control BuildRow(bool isHeaderRow, bool isHeader, int rowIndex, double min, double max, MetricDef def)
        {
            var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(140) } } };
            for (var c = 0; c < Factors.Length; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });

            // 行头（效益变动）
            var headText = new TextBlock
            {
                Text = isHeaderRow ? "效益 \\ 费用" : Factors[rowIndex].Display,
                FontSize = 12.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.Parse("#6B7280")),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var headCell = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#F3F4F6")),
                BorderBrush = new SolidColorBrush(Color.Parse("#1A000000")),
                BorderThickness = new Thickness(0, 0, 1, 1),
                Padding = new Thickness(10, 12),
                Child = headText
            };
            if (isHeaderRow)
            {
                headCell.CornerRadius = new CornerRadius(10, 0, 0, 0);
            }
            grid.Children.Add(headCell);

            for (var c = 0; c < Factors.Length; c++)
            {
                Border cellBorder;

                if (isHeader)
                {
                    var cellContent = new TextBlock
                    {
                        Text = Factors[c].Display,
                        FontSize = 12.5,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(Color.Parse("#6B7280")),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    cellBorder = new Border
                    {
                        Background = new SolidColorBrush(Color.Parse("#F3F4F6")),
                        BorderBrush = new SolidColorBrush(Color.Parse("#1A000000")),
                        BorderThickness = new Thickness(0, 0, 1, 1),
                        Padding = new Thickness(10, 12)
                    };
                    if (c == Factors.Length - 1)
                        cellBorder.CornerRadius = new CornerRadius(0, 10, 0, 0);
                    cellBorder.Child = cellContent;
                }
                else
                {
                    var value = _values?[rowIndex, c];
                    var isBase = rowIndex == 2 && c == 2;
                    cellBorder = new Border
                    {
                        BorderBrush = new SolidColorBrush(Color.Parse("#1A000000")),
                        BorderThickness = new Thickness(0, 0, 1, 1),
                        Padding = new Thickness(6, 6),
                        Background = Brushes.Transparent
                    };
                    if (isBase)
                    {
                        cellBorder.BorderBrush = new SolidColorBrush(Color.Parse("#2563EB"));
                        cellBorder.BorderThickness = new Thickness(2);
                    }

                    var inner = new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(6, 9),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        VerticalAlignment = VerticalAlignment.Stretch,
                        Child = new TextBlock
                        {
                            Text = value.HasValue ? def.Format(value.Value) : "—",
                            FontSize = 13,
                            FontWeight = value.HasValue ? FontWeight.SemiBold : FontWeight.Normal,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };

                    if (value.HasValue)
                    {
                        var (bg, fg) = HeatColor(value.Value, min, max, def.HigherIsBetter);
                        inner.Background = bg;
                        if (inner.Child is TextBlock tb)
                            tb.Foreground = fg;
                    }
                    else
                    {
                        inner.Background = new SolidColorBrush(Color.Parse("#F9FAFB"));
                        if (inner.Child is TextBlock tbEmpty)
                            tbEmpty.Foreground = new SolidColorBrush(Color.Parse("#9CA3AF"));
                    }

                    cellBorder.Child = inner;
                }

                Grid.SetColumn(cellBorder, c + 1);
                grid.Children.Add(cellBorder);
            }

            return grid;
        }

        // 红→浅灰→绿 色阶插值；深底用浅字保证对比度。
        // higherIsBetter=false 时反转色阶（如动态回收期：值越大越差，应偏红）
        private static (IBrush Background, IBrush Foreground) HeatColor(double value, double min, double max, bool higherIsBetter = true)
        {
            double t = max == min ? 0.5 : (value - min) / (max - min);
            if (!higherIsBetter)
                t = 1 - t;
            t = Math.Clamp(t, 0, 1);

            byte r, g, b;
            if (t < 0.5)
            {
                double k = t / 0.5;
                r = Lerp(220, 243, k); g = Lerp(38, 244, k); b = Lerp(38, 246, k);
            }
            else
            {
                double k = (t - 0.5) / 0.5;
                r = Lerp(243, 22, k); g = Lerp(244, 163, k); b = Lerp(246, 74, k);
            }

            double lum = 0.299 * r + 0.587 * g + 0.114 * b;
            var fg = lum < 140
                ? (IBrush)new SolidColorBrush(Colors.White)
                : new SolidColorBrush(Color.Parse("#111827"));
            return (new SolidColorBrush(Color.FromRgb(r, g, b)), fg);
        }

        private static byte Lerp(int a, int b, double k) => (byte)Math.Round(a + (b - a) * k);

        // 从单元格 JSON 节点中按当前指标提取数值，兼容多种键名写法
        private static double? ExtractMetricValue(JsonObject? cell, MatrixMetric metric)
        {
            if (cell == null)
                return null;

            JsonNode? node = metric switch
            {
                MatrixMetric.Npv => cell["累积净现值"] ?? cell["累计净现值"],
                MatrixMetric.Irr => cell["内部收益率(IRR)"] ?? cell["折现率"],
                MatrixMetric.Payback => cell["动态回收期"],
                MatrixMetric.Bc => cell["效费比"],
                _ => null
            };

            return ParseMetricNumber(node);
        }

        // 数值解析：兼容 { "值": x } 包装、单键对象、纯数字字符串；占位符 "<>" 与空值返回 null
        private static double? ParseMetricNumber(JsonNode? node)
        {
            if (node == null)
                return null;

            string raw;
            if (node is JsonObject obj)
            {
                if (obj.TryGetPropertyValue("值", out var v) && v != null)
                    raw = v.ToString();
                else if (obj.Count == 1)
                    raw = obj.First().Value?.ToString() ?? "";
                else
                    return null;
            }
            else
            {
                raw = node.ToString();
            }

            raw = (raw ?? "").Trim();
            if (raw.Length == 0 || raw == "<>")
                return null;

            // 去除可能存在的千分位与单位字符
            raw = raw.Replace(",", "").Replace("万元", "").Replace("年", "").Replace("%", "").Trim();

            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var num)
                ? num
                : double.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out num) ? num : null;
        }
    }
}