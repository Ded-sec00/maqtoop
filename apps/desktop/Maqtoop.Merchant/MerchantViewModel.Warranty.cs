using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Maqtoop.Merchant;

public sealed partial class MerchantViewModel
{
    const int MaxWarrantyOptions = 12;
    static readonly Dictionary<string, string> WarrantyTextLabels = new()
    {
        ["coverage"] = "التغطية",
        ["exclusions"] = "الاستثناءات",
        ["guarantorName"] = "اسم جهة الضمان",
        ["claimProcedure"] = "إجراءات المطالبة",
        ["startTerms"] = "بدء الضمان",
        ["replacementTerms"] = "ضمان الجهاز البديل"
    };

    int selectedWarrantyIndex = -1;
    JsonArray? WarrantyOptions => content["warrantyOptions"] as JsonArray;
    JsonObject? SelectedWarrantyOption => selectedWarrantyIndex >= 0 && selectedWarrantyIndex < WarrantyOptionCount
        ? WarrantyOptions![selectedWarrantyIndex] as JsonObject : null;
    public int WarrantyOptionCount => WarrantyOptions?.Count ?? 0;
    public int SelectedWarrantyIndex => selectedWarrantyIndex;
    public bool HasSelectedWarrantyOption => SelectedWarrantyOption != null;
    public bool CanAddWarrantyOption => CanEdit && WarrantyOptionCount < MaxWarrantyOptions;

    // The form binds each field to the currently selected option. JSON is also the draft's write snapshot source.
    public string this[string warrantyField] {
        get => WarrantyText(warrantyField);
        set => SetWarrantyField(warrantyField, value);
    }
    public string WarrantyText(string key) => SelectedWarrantyOption?[key]?.ToString() ?? "";

    public void SelectWarrantyOption(int index)
    {
        if (!dispatcher.CheckAccess()) { dispatcher.Invoke(() => SelectWarrantyOption(index)); return; }
        if (!CanNavigate || !editorOpen || index < 0 || index >= WarrantyOptionCount || index == selectedWarrantyIndex) return;
        selectedWarrantyIndex = index;
        Raise(nameof(SelectedWarrantyIndex), System.Windows.Data.Binding.IndexerName);
    }

    public void AddWarrantyOption()
    {
        if (!dispatcher.CheckAccess()) { dispatcher.Invoke(AddWarrantyOption); return; }
        if (!CanAddWarrantyOption) return;
        var options = WarrantyOptions;
        if (options == null) content["warrantyOptions"] = options = new JsonArray();
        options.Add(new JsonObject());
        selectedWarrantyIndex = options.Count - 1;
        error = null;
        Notify();
    }

    public void RemoveWarrantyOption()
    {
        if (!dispatcher.CheckAccess()) { dispatcher.Invoke(RemoveWarrantyOption); return; }
        if (!CanEdit || !HasSelectedWarrantyOption) return;
        var options = WarrantyOptions!;
        options.RemoveAt(selectedWarrantyIndex);
        selectedWarrantyIndex = Math.Min(selectedWarrantyIndex, options.Count - 1);
        error = null;
        Notify();
    }

    public void SetWarrantyField(string key, string? value)
    {
        if (!dispatcher.CheckAccess()) { dispatcher.Invoke(() => SetWarrantyField(key, value)); return; }
        if (!CanEdit || SelectedWarrantyOption is not { } option || value == null) return;
        if (key is not ("duration" or "unit" or "guarantorKind") && !WarrantyTextLabels.ContainsKey(key)) return;

        if (string.IsNullOrWhiteSpace(value)) {
            if (!option.Remove(key)) return;
        } else {
            if (key == "unit" && value is not ("day" or "month" or "year")) return;
            if (key == "guarantorKind" && value is not ("manufacturer" or "agent" or "supplier" or "other")) return;
            JsonNode input = key == "duration" && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int duration)
                ? JsonValue.Create(duration) : JsonValue.Create(value);
            if (JsonNode.DeepEquals(option[key], input)) return;
            option[key] = input;
        }
        error = null;
        Notify();
    }

    string? WarrantyValidationError()
    {
        if (WarrantyOptions is not { } options) return null;
        for (var i = 0; i < options.Count; i++) {
            if (options[i] is not JsonObject option) return $"تحقق من خيار الضمان {i + 1}.";
            if (option["duration"] is JsonNode duration && (duration is not JsonValue number
                    || !number.TryGetValue<int>(out var durationValue) || durationValue is < 1 or > 9999))
                return $"أدخل مدة صحيحة بين 1 و9999 في خيار الضمان {i + 1} أو اتركها فارغة.";
            foreach (var (key, label) in WarrantyTextLabels) {
                var limit = key == "guarantorName" ? 200 : 2000;
                if (option[key] is JsonNode text && text.ToString().EnumerateRunes().Count() > limit)
                    return $"حقل «{label}» في خيار الضمان {i + 1} يتجاوز {limit} حرفًا.";
            }
        }
        return null;
    }
}
