using System;
using System.Text.Json.Nodes;

namespace EconomicEvaluation.Client.Models;

public sealed partial class ProjectDocument
{
    public void EnsureCustomItemsAreRemovable()
    {
        EnsureCustomItemsAreRemovableForSection("投资成本");
        EnsureCustomItemsAreRemovableForSection("费用");
        EnsureCustomItemsAreRemovableForSection("效益");
    }

    private void EnsureCustomItemsAreRemovableForSection(string section)
    {
        if (TryGetObject(section) is not JsonObject sec)
            return;

        var projectResult = Root[ProjectResultKey] as JsonObject;
        var projectResultSection = projectResult?[section] as JsonObject;

        if (projectResultSection is not null)
        {
            foreach (var kvp in projectResultSection)
            {
                var itemName = (kvp.Key ?? "").Trim();
                if (IsIgnoredSectionChildKey(itemName))
                    continue;
                if (!itemName.StartsWith("自定义_", StringComparison.Ordinal))
                    continue;
                if (sec.ContainsKey(itemName))
                    continue;
                if (kvp.Value is not JsonObject resultItemObj)
                    continue;

                var cloned = resultItemObj.DeepClone() as JsonObject ?? new JsonObject();
                if (!cloned.ContainsKey("参数"))
                    cloned["参数"] = new JsonObject();
                if (!cloned.ContainsKey("单位"))
                    cloned["单位"] = new JsonArray("");
                if (!cloned.ContainsKey("计算公式"))
                    cloned["计算公式"] = "";
                if (!cloned.ContainsKey("计算结果"))
                    cloned["计算结果"] = new JsonObject();
                cloned[RemovableFlagKey] = true;

                sec[itemName] = cloned;
                resultItemObj[RemovableFlagKey] = true;
            }
        }

        foreach (var kvp in sec)
        {
            var itemName = (kvp.Key ?? "").Trim();
            if (IsIgnoredSectionChildKey(itemName))
                continue;
            if (!itemName.StartsWith("自定义_", StringComparison.Ordinal))
                continue;
            if (kvp.Value is not JsonObject itemObj)
                continue;

            itemObj[RemovableFlagKey] = true;

            if (projectResultSection?[itemName] is JsonObject resultItemObj)
                resultItemObj[RemovableFlagKey] = true;
        }
    }
}
