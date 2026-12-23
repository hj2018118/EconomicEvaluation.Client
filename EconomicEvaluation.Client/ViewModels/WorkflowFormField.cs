namespace EconomicEvaluation.Client.ViewModels;

public class WorkflowFormField
{
    public string FieldName { get; }
    public string Rule { get; }
    public bool IsNumeric { get; }

    public WorkflowFormField(string fieldName, string rule, bool isNumeric)
    {
        FieldName = fieldName;
        Rule = rule;
        IsNumeric = isNumeric;
    }
}