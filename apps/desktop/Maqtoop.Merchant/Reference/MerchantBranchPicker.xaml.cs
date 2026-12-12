using System.Windows.Controls;
using System.Windows.Media;
using Maqtoop.Desktop.Core;

namespace Maqtoop.Desktop;

internal partial class MerchantBranchPicker : UserControl
{
    internal event Action<OptionItem>? Confirmed;
    internal event Action? Cancelled;

    sealed record BranchCard(OptionItem Branch, bool IsCurrent, ImageSource Store, ImageSource SelectedStore, ImageSource Check)
    {
        public string Title => $"{Branch.Label} · {Branch.Id}";
        public string Status => IsCurrent ? "نشط حاليًا" : "متاح للاختيار";
    }

    internal MerchantBranchPicker(IEnumerable<OptionItem> branches, string? currentId,
        ImageSource store, ImageSource selectedStore, ImageSource check)
    {
        InitializeComponent();
        var cards = branches.Select(branch => new BranchCard(branch, branch.Id == currentId, store, selectedStore, check)).ToArray();
        Branches.ItemsSource = cards;
        Branches.SelectedItem = cards.FirstOrDefault(card => card.IsCurrent);
        Confirm.IsEnabled = Branches.SelectedItem != null;
        Branches.SelectionChanged += (_, _) => Confirm.IsEnabled = Branches.SelectedItem != null;
        Confirm.Click += (_, _) =>
        {
            if (Branches.SelectedItem is BranchCard card) Confirmed?.Invoke(card.Branch);
        };
        Cancel.Click += (_, _) => Cancelled?.Invoke();
    }
}
