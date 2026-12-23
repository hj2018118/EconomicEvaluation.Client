using System.Collections.ObjectModel;
using EconomicEvaluation.Client.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace EconomicEvaluation.Client.ViewModels;

public partial class InvestmentCostViewModel : TableViewModel
{
    // 存储当前加载的项目文档，可为null表示未加载任何项目
    private ProjectDocument? _projectDocument;

    // 构造函数：初始化投资成本视图模型，设置页面标题
    public InvestmentCostViewModel()
    {
        Title = "投资成本";
    }

    // 加载项目数据的入口方法：接收项目文档并刷新表格显示
    public void LoadData(ProjectDocument? projectDocument)
    {
        // 保存传入的项目文档到私有字段
        _projectDocument = projectDocument;
        // 调用刷新方法更新表格内容
        RefreshTable();
    }

    // 刷新表格数据的核心方法：重新从项目文档中读取数据并构建表格
    public void RefreshTable()
    {
        // 先清空表格原有内容，避免旧数据残留
        ClearTable();

        // 检查项目文档是否为空（未打开或创建项目）
        if (_projectDocument is null)
        {
            // 设置错误提示信息，提示用户先操作项目文件
            ErrorMessage = "请先打开或创建项目文件";
            // 终止后续加载流程
            return;
        }

        // 清除之前的错误信息，准备加载新数据
        ErrorMessage = "";

        try
        {
            var itemNames = ProjectResult.GetItemNames(_projectDocument, "投资成本");
            var years = ProjectResult.GetYearsByParam(_projectDocument, "投资成本");

            // 检查是否获取到有效的年度数据，如果没有年度数据则提示用户
            if (years.Count == 0)
            {
                ErrorMessage = "暂无可用年度数据";
                // 终止后续加载流程
                return;
            }

            // 清空表格原有的表头，准备重建表头
            Headers.Clear();
            // 添加第一列表头"项目"，用于标识每一行的成本项名称
            Headers.Add("项目");
            // 遍历所有年度，依次添加到表头中，形成年度列
            foreach (var year in years)
            {
                Headers.Add(year);
            }

            // 遍历所有成本项，为每个成本项创建一行数据
            foreach (var itemName in itemNames)
            {
                // 创建新的表格行对象
                var row = new TableRow();
                // 第一个单元格添加成本项名称，作为行的标识
                row.Cells.Add(itemName);
                
                // 遍历所有年度，为当前成本项的每个年度添加对应的值
                foreach (var year in years)
                {
                    var value = ProjectResult.GetItemDisplayValue(_projectDocument, "投资成本", itemName, year);
                    row.Cells.Add(value);
                }
                // 将构建完成的行添加到表格的行集合中，完成该行的渲染
                Rows.Add(row);
            }

            // 创建合计行，标记为合计行（会有特殊的样式处理）
            var totalRow = new TableRow { IsTotal = true };
            // 合计行的第一个单元格添加"合计"标识
            totalRow.Cells.Add("合计");
            // 遍历所有年度，为每个年度添加该年度的投资成本总和
            foreach (var year in years)
            {
                var total = ProjectResult.GetSectionTotalDisplayByDisplayValue(_projectDocument, "投资成本", year);
                totalRow.Cells.Add(total);
            }
            // 将合计行添加到表格的行集合中，显示在所有成本项的最后
            Rows.Add(totalRow);
        }
        // 捕获加载过程中可能出现的所有异常
        catch (System.Exception ex)
        {
            // 将异常信息设置为错误提示，方便用户排查问题
            ErrorMessage = $"加载数据失败: {ex.Message}";
        }
    }
}
