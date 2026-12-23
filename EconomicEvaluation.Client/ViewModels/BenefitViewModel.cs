using System.Collections.ObjectModel;
using EconomicEvaluation.Client.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace EconomicEvaluation.Client.ViewModels;

public partial class BenefitViewModel : TableViewModel
{
    private ProjectDocument? _projectDocument;

    public BenefitViewModel()
    {
        Title = "效益";
    }

    public void LoadData(ProjectDocument? projectDocument)
    {
        _projectDocument = projectDocument;
        RefreshTable();
    }

    public void RefreshTable()
    {
        ClearTable();

        if (_projectDocument is null)
        {
            ErrorMessage = "请先打开或创建项目文件";
            return;
        }

        ErrorMessage = "";

        try
        {
            var itemNames = ProjectResult.GetItemNames(_projectDocument, "效益");
            var years = ProjectResult.GetYearsByParam(_projectDocument, "效益");

            if (years.Count == 0)
            {
                ErrorMessage = "暂无可用年度数据";
                return;
            }

            Headers.Clear();
            Headers.Add("项目");
            foreach (var year in years)
            {
                Headers.Add(year);
            }

            foreach (var itemName in itemNames)
            {
                var row = new TableRow();
                row.Cells.Add(itemName);
                
                foreach (var year in years)
                {
                    var value = ProjectResult.GetItemDisplayValue(_projectDocument, "效益", itemName, year);
                    row.Cells.Add(value);
                }
                Rows.Add(row);
            }

            var totalRow = new TableRow { IsTotal = true };
            totalRow.Cells.Add("合计");
            foreach (var year in years)
            {
                var total = ProjectResult.GetSectionTotalDisplayByDisplayValue(_projectDocument, "效益", year);
                totalRow.Cells.Add(total);
            }
            Rows.Add(totalRow);
        }
        catch (System.Exception ex)
        {
            ErrorMessage = $"加载数据失败: {ex.Message}";
        }
    }
}
