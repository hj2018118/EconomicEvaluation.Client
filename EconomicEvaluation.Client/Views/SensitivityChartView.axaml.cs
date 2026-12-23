using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using EconomicEvaluation.Client.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace EconomicEvaluation.Client.Views
{
    /// <summary>
    /// 敏感性分析原生折线图控件：绘制折现率变动（-30%..+30%）下 ENPV 与 EIRR 的变化趋势，
    /// 纯 Avalonia 控件实现（无第三方图表库），桌面端与浏览器端通用。
    /// 支持 ENPV 左轴 / EIRR 右轴刻度、基准 0% 竖直虚线、图例点击切换序列显隐。
    /// </summary>
    public partial class SensitivityChartView : UserControl
    {
        // ENPV 序列颜色，沿用原 Chart.js 配色 rgb(54,162,235)
        private static readonly IBrush EnpvBrush = new SolidColorBrush(Color.Parse("#36A2EB"));
        // EIRR 序列颜色，沿用原 Chart.js 配色 rgb(75,192,192)
        private static readonly IBrush EirrBrush = new SolidColorBrush(Color.Parse("#4BC0C0"));
        // 基线与刻度文本颜色
        private static readonly IBrush ZeroLineBrush = new SolidColorBrush(Color.Parse("#9CA3AF"));
        private static readonly IBrush TickTextBrush = new SolidColorBrush(Color.Parse("#6B7280"));
        // 网格线颜色
        private static readonly IBrush GridLineBrush = new SolidColorBrush(Color.Parse("#E5E7EB"));

        // X 轴变动范围（%）
        private const double MinVariation = -30;
        private const double MaxVariation = 30;

        private IReadOnlyList<SensitivityResult>? _results;
        // 图例显隐状态
        private bool _showEnpv = true;
        private bool _showEirr = true;

        public SensitivityChartView()
        {
            InitializeComponent();
            // 布局完成后尺寸确定，需重绘一次
            PlotCanvas.SizeChanged += (_, _) => Redraw();
            // 图例点击切换序列显隐
            if (EnpvLegend != null)
                EnpvLegend.PointerPressed += (_, _) => ToggleSeries(true);
            if (EirrLegend != null)
                EirrLegend.PointerPressed += (_, _) => ToggleSeries(false);
        }

        /// <summary>
        /// 设置敏感性分析数据并触发重绘；数据为空时仅保留图例。
        /// </summary>
        public void SetData(IReadOnlyList<SensitivityResult>? results)
        {
            _results = results;
            Redraw();
        }

        private void ToggleSeries(bool enpv)
        {
            if (enpv) _showEnpv = !_showEnpv;
            else _showEirr = !_showEirr;

            ApplyLegendState();
            Redraw();
        }

        // 图例隐藏时降低透明度并加删除线效果（用半透明表示）
        private void ApplyLegendState()
        {
            if (EnpvLegend != null) EnpvLegend.Opacity = _showEnpv ? 1.0 : 0.35;
            if (EirrLegend != null) EirrLegend.Opacity = _showEirr ? 1.0 : 0.35;
        }

        private void Redraw()
        {
            if (PlotCanvas == null)
                return;

            PlotCanvas.Children.Clear();

            var results = _results;
            if (results == null || results.Count == 0)
                return;

            double width = PlotCanvas.Bounds.Width;
            double height = PlotCanvas.Bounds.Height;
            if (width <= 0 || height <= 0)
                return;

            // 左右留白容纳双轴刻度文本；上下留出轴单位说明文字空间
            const double padLeft = 52;
            const double padRight = 46;
            const double padTop = 28;
            const double padBottom = 40;
            double plotWidth = width - padLeft - padRight;
            double plotHeight = height - padTop - padBottom;
            if (plotWidth <= 0 || plotHeight <= 0)
                return;

            // X 轴：折现率变动 -30..+30 线性映射
            Func<double, double> xMap = v => padLeft + (v - MinVariation) / (MaxVariation - MinVariation) * plotWidth;

            // ENPV 纵向范围（含 0 基线）
            var enpvValues = results.Select(r => r.ENPV).ToList();
            double eMin = Math.Min(0, enpvValues.Min());
            double eMax = Math.Max(0, enpvValues.Max());
            if (eMin == eMax) { eMin -= 1; eMax += 1; }
            double ePad = (eMax - eMin) * 0.12;
            eMin -= ePad; eMax += ePad;
            Func<double, double> yEnpv = v => padTop + (eMax - v) / (eMax - eMin) * plotHeight;

            // EIRR 纵向范围（独立缩放）
            var eirrValues = results.Select(r => r.EIRR).ToList();
            double iMin = eirrValues.Min();
            double iMax = eirrValues.Max();
            if (iMin == iMax) { iMin -= 1; iMax += 1; }
            Func<double, double> yEirr = v => padTop + (iMax - v) / (iMax - iMin) * plotHeight;

            // 横向网格线 + ENPV 左轴刻度（3 等分 4 个刻度值）
            for (int i = 0; i <= 3; i++)
            {
                double v = eMin + (eMax - eMin) * i / 3;
                double y = yEnpv(v);
                var grid = new Line
                {
                    StartPoint = new Point(padLeft, y),
                    EndPoint = new Point(width - padRight, y),
                    Stroke = GridLineBrush,
                    StrokeThickness = 1
                };
                PlotCanvas.Children.Add(grid);

                var label = new TextBlock
                {
                    Text = v.ToString("F0", CultureInfo.InvariantCulture),
                    FontSize = 10,
                    Foreground = TickTextBrush
                };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label, padLeft - 8 - label.DesiredSize.Width);
                Canvas.SetTop(label, y - label.DesiredSize.Height / 2);
                PlotCanvas.Children.Add(label);
            }

            // EIRR 右轴刻度
            if (_showEirr)
            {
                for (int i = 0; i <= 3; i++)
                {
                    double v = iMin + (iMax - iMin) * i / 3;
                    double y = yEirr(v);
                    var label = new TextBlock
                    {
                        Text = v.ToString("F1", CultureInfo.InvariantCulture),
                        FontSize = 10,
                        Foreground = EirrBrush
                    };
                    label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Canvas.SetLeft(label, width - padRight + 8);
                    Canvas.SetTop(label, y - label.DesiredSize.Height / 2);
                    PlotCanvas.Children.Add(label);
                }
            }

            // X 轴刻度标签
            foreach (var v in new double[] { -30, -20, -10, 0, 10, 20, 30 })
            {
                var label = new TextBlock
                {
                    Text = (v > 0 ? "+" : "") + v.ToString(CultureInfo.InvariantCulture) + "%",
                    FontSize = 10,
                    Foreground = TickTextBrush
                };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label, xMap(v) - label.DesiredSize.Width / 2);
                Canvas.SetTop(label, height - padBottom + 6);
                PlotCanvas.Children.Add(label);
            }

            // 轴单位说明：左上 ENPV / 右上 EIRR / 底部变动幅度
            var enpvCaption = new TextBlock
            {
                Text = "ENPV（万元）",
                FontSize = 10,
                Foreground = EnpvBrush
            };
            PlotCanvas.Children.Add(enpvCaption);

            if (_showEirr)
            {
                var eirrCaption = new TextBlock
                {
                    Text = "EIRR（%）",
                    FontSize = 10,
                    Foreground = EirrBrush
                };
                eirrCaption.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(eirrCaption, Math.Max(padLeft, width - eirrCaption.DesiredSize.Width - 2));
                Canvas.SetTop(eirrCaption, 0);
                PlotCanvas.Children.Add(eirrCaption);
            }

            var xCaption = new TextBlock
            {
                Text = "折现率变动幅度（%）",
                FontSize = 10,
                Foreground = TickTextBrush
            };
            xCaption.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(xCaption, padLeft + (plotWidth - xCaption.DesiredSize.Width) / 2);
            Canvas.SetTop(xCaption, height - 16);
            PlotCanvas.Children.Add(xCaption);

            // 基准 0% 竖直虚线 + 顶部标注
            double x0 = xMap(0);
            DrawVerticalDash(x0, padTop, height - padBottom);
            var baseLabel = new TextBlock
            {
                Text = "基准折现率",
                FontSize = 10,
                Foreground = TickTextBrush
            };
            baseLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(baseLabel, x0 - baseLabel.DesiredSize.Width / 2);
            Canvas.SetTop(baseLabel, 0);
            PlotCanvas.Children.Add(baseLabel);

            // ENPV 的 0 基线横向虚线
            if (_showEnpv && eMin < 0 && eMax > 0)
            {
                DrawHorizontalDash(padLeft, width - padRight, yEnpv(0));
            }

            // 序列绘制
            if (_showEnpv)
                DrawSeries(results, r => r.ENPV, EnpvBrush, xMap, yEnpv, true);
            if (_showEirr)
                DrawSeries(results, r => r.EIRR, EirrBrush, xMap, yEirr, false);
        }

        // 竖直虚线（短横线段序列绘制）
        private void DrawVerticalDash(double x, double yStart, double yEnd)
        {
            const double dashLength = 5;
            const double gapLength = 4;
            double cursor = yStart;
            while (cursor < yEnd)
            {
                double segmentEnd = Math.Min(cursor + dashLength, yEnd);
                var segment = new Line
                {
                    StartPoint = new Point(x, cursor),
                    EndPoint = new Point(x, segmentEnd),
                    Stroke = ZeroLineBrush,
                    StrokeThickness = 1
                };
                PlotCanvas.Children.Add(segment);
                cursor = segmentEnd + gapLength;
            }
        }

        // 横向虚线（短横线段序列绘制）
        private void DrawHorizontalDash(double xStart, double xEnd, double y)
        {
            const double dashLength = 6;
            const double gapLength = 4;
            double cursor = xStart;
            while (cursor < xEnd)
            {
                double segmentEnd = Math.Min(cursor + dashLength, xEnd);
                var segment = new Line
                {
                    StartPoint = new Point(cursor, y),
                    EndPoint = new Point(segmentEnd, y),
                    Stroke = ZeroLineBrush,
                    StrokeThickness = 1
                };
                PlotCanvas.Children.Add(segment);
                cursor = segmentEnd + gapLength;
            }
        }

        // 绘制单个指标序列：折线 + 数据点 + 首末极值标注
        private void DrawSeries(
            IReadOnlyList<SensitivityResult> results,
            Func<SensitivityResult, double> selector,
            IBrush brush,
            Func<double, double> xMap,
            Func<double, double> yMap,
            bool isEnpv)
        {
            // 折线（Avalonia 的 Polyline.Points 为点列表）
            var points = new List<Point>();
            for (var i = 0; i < results.Count; i++)
            {
                points.Add(new Point(xMap(results[i].Variation), yMap(selector(results[i]))));
            }
            var polyline = new Polyline { Points = points, Stroke = brush, StrokeThickness = 2 };
            PlotCanvas.Children.Add(polyline);

            // 数据点
            for (var i = 0; i < results.Count; i++)
            {
                var x = xMap(results[i].Variation);
                var y = yMap(selector(results[i]));
                var dot = new Ellipse { Width = 6, Height = 6, Fill = brush };
                Canvas.SetLeft(dot, x - 3);
                Canvas.SetTop(dot, y - 3);
                PlotCanvas.Children.Add(dot);
            }

            // 极值标注
            var values = results.Select(selector).ToList();
            var minValue = values.Min();
            var maxValue = values.Max();
            AddAnnotation(results[values.IndexOf(minValue)].Variation, minValue, xMap, yMap, brush);
            if (minValue != maxValue)
                AddAnnotation(results[values.IndexOf(maxValue)].Variation, maxValue, xMap, yMap, brush);
        }

        // 在数据点旁标注指标数值，靠近右边界时向左偏移避免溢出
        private void AddAnnotation(double variation, double value, Func<double, double> xMap, Func<double, double> yMap, IBrush brush)
        {
            var text = new TextBlock
            {
                Text = value.ToString("F1", CultureInfo.InvariantCulture),
                FontSize = 10,
                Foreground = brush
            };
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double textWidth = text.DesiredSize.Width;
            double x = xMap(variation);
            double left = x + 6;
            if (left + textWidth > PlotCanvas.Bounds.Width)
                left = x - 6 - textWidth;
            Canvas.SetLeft(text, left);
            Canvas.SetTop(text, Math.Max(0, yMap(value) - 14));
            PlotCanvas.Children.Add(text);
        }
    }
}