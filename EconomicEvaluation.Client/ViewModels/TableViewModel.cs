using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace EconomicEvaluation.Client.ViewModels;

// 表格行数据模型类，存储单行表格的所有单元格内容和行属性
public class TableRow
{
    // 私有只读字段，存储单元格文本的可观测集合，初始化空集合
    private readonly ObservableCollection<string> _cells = new();
    // 公开的单元格集合属性，提供只读访问权限，仅允许在类内部修改集合
    public ObservableCollection<string> Cells => _cells;
    // 标记当前行是否为表头行，标识是否是表格的标题行
    public bool IsHeader { get; set; }
    // 标记当前行是否为总计行，标识是否是表格的统计汇总行
    public bool IsTotal { get; set; }
    // 存储原始数据项的名称，用于关联行对应的原始业务数据标识
    public string? OriginalItemName { get; set; }
    // 记录当前行所属章节，便于表格控件回写与删除时定位真实节点
    public string? SectionName { get; set; }

    // 索引器，通过索引快速访问指定位置的单元格文本
    public string this[int index]
    {
        get
        {
            // 检查索引是否在有效范围内，避免数组越界
            if (index >= 0 && index < _cells.Count)
                // 索引有效时返回对应位置的单元格文本
                return _cells[index];
            // 索引无效时返回空字符串，避免空引用异常
            return string.Empty;
        }
    }
}

// 表格视图模型类，继承自ObservableObject，支持MVVM属性变更通知
public partial class TableViewModel : ObservableObject
{
    // 表格的标题文本，ObservableProperty特性自动生成属性变更通知
    [ObservableProperty]
    private string _title = string.Empty;

    // 存储表头列名的可观测集合，随集合变更自动更新UI
    [ObservableProperty]
    private ObservableCollection<string> _headers = new();

    // 存储所有表格行的可观测集合，行数据变更自动同步到界面
    [ObservableProperty]
    private ObservableCollection<TableRow> _rows = new();

    // 计算属性，获取表格的总列数，等于表头集合的长度
    public int ColumnCount => Headers.Count;

    // 标记表格是否正在加载数据，用于控制加载状态UI显示
    [ObservableProperty]
    private bool _isLoading;

    // 存储错误信息文本，加载失败时显示给用户的提示内容
    [ObservableProperty]
    private string _errorMessage = string.Empty;

    // 清空表格所有数据的保护方法，重置表头和行集合
    protected void ClearTable()
    {
        // 清空所有表头列名
        Headers.Clear();
        // 清空所有表格行数据
        Rows.Clear();
    }

    // 添加表头行的保护方法，接收可变数量的单元格文本参数
    protected void AddHeaderRow(params string[] cells)
    {
        // 创建新的表格行对象，标记为表头行
        var row = new TableRow { IsHeader = true };
        // 遍历所有传入的单元格文本，依次添加到行的单元格集合中
        foreach (var cell in cells)
            row.Cells.Add(cell);
        // 将构建完成的表头行添加到表格总行集合中
        Rows.Add(row);
    }

    // 添加普通数据行的保护方法，接收可变数量的单元格文本参数
    protected void AddDataRow(params string[] cells)
    {
        // 创建普通的表格行对象，无需特殊标记
        var row = new TableRow();
        // 遍历所有传入的单元格文本，依次添加到行的单元格集合中
        foreach (var cell in cells)
            row.Cells.Add(cell);
        // 将构建完成的数据行添加到表格总行集合中
        Rows.Add(row);
    }

    // 添加总计汇总行的保护方法，接收可变数量的单元格文本参数
    protected void AddTotalRow(params string[] cells)
    {
        // 创建新的表格行对象，标记为汇总总计行
        var row = new TableRow { IsTotal = true };
        // 遍历所有传入的单元格文本，依次添加到行的单元格集合中
        foreach (var cell in cells)
            row.Cells.Add(cell);
        // 将构建完成的总计行添加到表格总行集合中
        Rows.Add(row);
    }
}
