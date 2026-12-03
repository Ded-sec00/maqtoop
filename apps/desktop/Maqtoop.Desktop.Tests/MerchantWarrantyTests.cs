using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Maqtoop.Desktop.Core;
using Maqtoop.Merchant;
using static Maqtoop.Desktop.Tests.Program;

namespace Maqtoop.Desktop.Tests;

internal static class MerchantWarrantyTests
{
    internal static async Task Run()
    {
        await Test("merchant-warranty-form-edits-and-purges-private-fields", "state", async () => {
            using var vm = new MerchantViewModel(new SessionGuard(new FakeApi(), "merchant"));
            var window = new MainWindow(vm);
            try {
                await StartDraft(vm);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Step = "add blank option in the merchant window";
                var add = window.FindName("WarrantyAddButton") as Button;
                Check(add?.IsEnabled == true);
                add!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var options = vm.Content["warrantyOptions"]?.AsArray();
                Check(options?.Count == 1 && options[0]!.AsObject().Count == 0);

                Step = "edit private guarantor in the merchant window";
                var name = (TextBox)window.FindName("WarrantyGuarantorName");
                name.SetCurrentValue(TextBox.TextProperty, "Synthetic private guarantor");
                Check(vm.Content["warrantyOptions"]![0]!["guarantorName"]!.GetValue<string>() == name.Text);
                var unit = (ComboBox)window.FindName("WarrantyUnit");
                unit.SetCurrentValue(ComboBox.SelectedValueProperty, "year");
                Check(vm.WarrantyText("unit") == "year");
                Step = "switch and remove options in the merchant window";
                add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(name.Text == "" && (string?)unit.SelectedValue == "");
                name.SetCurrentValue(TextBox.TextProperty, "Second synthetic guarantor");
                var picker = (ComboBox)window.FindName("WarrantyPicker");
                picker.SelectedIndex = 0;
                Check(name.Text == "Synthetic private guarantor" && (string?)unit.SelectedValue == "year");
                unit.SetCurrentValue(ComboBox.SelectedValueProperty, "");
                Check(!vm.Content["warrantyOptions"]![0]!.AsObject().ContainsKey("unit"));
                var remove = (Button)window.FindName("WarrantyRemoveButton");
                remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(vm.WarrantyOptionCount == 1 && name.Text == "Second synthetic guarantor");
                Step = "purge editor on lock";
                vm.LockSession();
                await Dispatcher.Yield(DispatcherPriority.Background);
                Check(!vm.ProtectedVisible && vm.Content.Count == 0 && name.Text.Length == 0 && !name.CanUndo);
            } finally { window.Close(); }
        });

        await Test("merchant-warranty-partial-and-complete-options-round-trip", "state", async () => {
            using var api = new FakeApi();
            var writes = new List<WriteIntent>();
            api.Write = (_, intent) => {
                writes.Add(intent);
                return Task.FromResult(new Draft("synthetic", "1", "draft", 1, 1, JsonNode.Parse(intent.Body)!.AsObject(), []));
            };
            using var vm = new MerchantViewModel(new SessionGuard(api, "merchant"));
            await StartDraft(vm);
            vm.SetField("proposedWarranty", "Legacy free text");
            Check(vm.WarrantyOptionCount == 0 && vm.SelectedWarrantyIndex == -1);
            vm.AddWarrantyOption();
            vm.SetWarrantyField("duration", "6");
            vm.SetWarrantyField("unit", "month");
            vm.SetWarrantyField("coverage", "Covered parts");
            vm.SetWarrantyField("exclusions", "Accidental damage");
            vm.SetWarrantyField("guarantorKind", "supplier");
            vm.SetWarrantyField("guarantorName", "Synthetic supplier");
            vm.SetWarrantyField("claimProcedure", "Provide the serial number");
            vm.SetWarrantyField("startTerms", "From documented handover");
            vm.SetWarrantyField("replacementTerms", "For the original remaining term");
            vm.SetWarrantyField("saleAmount", "10");
            vm.SetWarrantyField("approved", "true");
            vm.AddWarrantyOption();
            Check(vm.SelectedWarrantyIndex == 1 && vm.WarrantyText("duration") == "" && vm.WarrantyText("unit") == "");
            vm.SetWarrantyField("coverage", "Pending terms");
            Check(vm.Valid);
            await vm.SaveAsync();
            var expected = JsonNode.Parse("""
                [{"duration":6,"unit":"month","coverage":"Covered parts","exclusions":"Accidental damage",
                  "guarantorKind":"supplier","guarantorName":"Synthetic supplier","claimProcedure":"Provide the serial number",
                  "startTerms":"From documented handover","replacementTerms":"For the original remaining term"},{"coverage":"Pending terms"}]
                """);
            Check(JsonNode.DeepEquals(JsonNode.Parse(writes.Single().Body)!["warrantyOptions"], expected));
            Check(!vm.Dirty && vm.CanSubmit && vm.Text("proposedWarranty") == "Legacy free text");
            vm.SelectWarrantyOption(0);
            Check(vm.WarrantyText("duration") == "6" && vm.WarrantyText("guarantorName") == "Synthetic supplier");
            vm.SetWarrantyField("coverage", "Revised coverage");
            vm.SelectWarrantyOption(1);
            Check(vm.WarrantyText("coverage") == "Pending terms");
            vm.RemoveWarrantyOption();
            Check(vm.SelectedWarrantyIndex == 0 && vm.WarrantyText("coverage") == "Revised coverage");
            vm.RemoveWarrantyOption();
            await vm.SaveAsync();
            var edit = JsonNode.Parse(writes[1].Body)!;
            Check(writes[1].Method == "PATCH" && edit["expectedVersion"]!.GetValue<int>() == 1 && edit["warrantyOptions"]!.AsArray().Count == 0);
        });

        await Test("merchant-warranty-validation-includes-unselected-options", "state", async () => {
            var writes = 0;
            using var api = new FakeApi { Write = (_, _) => { writes++; throw new InvalidOperationException(); } };
            using var vm = new MerchantViewModel(new SessionGuard(api, "merchant"));
            await StartDraft(vm);
            for (var i = 0; i < 13; i++) vm.AddWarrantyOption();
            Check(vm.WarrantyOptionCount == 12 && !vm.CanAddWarrantyOption);
            vm.SelectWarrantyOption(0);
            foreach (var value in new[] { "0", "-1", "1.5", "10000", "text" }) {
                vm.SetWarrantyField("duration", value);
                Check(!vm.Valid);
            }
            vm.SelectWarrantyOption(11);
            await vm.SaveAsync();
            Check(writes == 0 && vm.Error?.Contains("1") == true);
            vm.SelectWarrantyOption(0);
            vm.SetWarrantyField("duration", "9999");
            Check(vm.Valid && vm.WarrantyText("unit") == "");
            vm.SetWarrantyField("duration", "");
            vm.SetWarrantyField("unit", "week");
            vm.SetWarrantyField("guarantorKind", "platform");
            Check(vm.Content["warrantyOptions"]![0]!.AsObject().Count == 0);
            var privateName = string.Concat(Enumerable.Repeat("📱", 200));
            vm.SetWarrantyField("guarantorName", privateName);
            Check(vm.Valid);
            vm.SetWarrantyField("guarantorName", privateName + "x");
            Check(!vm.Valid);
            vm.SetWarrantyField("guarantorName", "");
            vm.SetWarrantyField("claimProcedure", new string('a', 2000));
            Check(vm.Valid);
            vm.SetWarrantyField("claimProcedure", new string('a', 2001));
            Check(!vm.Valid);
        });

        await Test("merchant-warranty-retry-keeps-original-options-and-read-only-state", "state", async () => {
            using var api = new FakeApi();
            var attempts = new List<WriteIntent>();
            api.Write = (_, intent) => {
                attempts.Add(intent);
                if (attempts.Count == 1) throw new ApiException(null, "TIMEOUT", "Synthetic timeout");
                return Task.FromResult(new Draft("synthetic", "1", "pending_review", 2, 1, JsonNode.Parse(intent.Body)!.AsObject(), []));
            };
            using var vm = new MerchantViewModel(new SessionGuard(api, "merchant"));
            await StartDraft(vm);
            vm.AddWarrantyOption();
            vm.SetWarrantyField("guarantorName", "Synthetic private name");
            vm.AddWarrantyOption();
            vm.SetWarrantyField("unit", "day");
            await vm.SaveAsync();
            var before = vm.Content["warrantyOptions"]!.DeepClone();
            vm.AddWarrantyOption();
            vm.RemoveWarrantyOption();
            vm.SetWarrantyField("duration", "30");
            Check(vm.HasPending && JsonNode.DeepEquals(before, vm.Content["warrantyOptions"]));
            vm.LockSession();
            Check(vm.WarrantyOptionCount == 0 && vm.WarrantyText("guarantorName") == "");
            await vm.ResumeAsync();
            await vm.RetryAsync();
            Check(attempts.Count == 2 && ReferenceEquals(attempts[0], attempts[1]) && !vm.HasPending && !vm.CanEdit);
            vm.SelectWarrantyOption(0);
            Check(vm.WarrantyText("guarantorName") == "Synthetic private name");
            vm.SetWarrantyField("guarantorName", "changed");
            vm.RemoveWarrantyOption();
            vm.AddWarrantyOption();
            Check(JsonNode.DeepEquals(before, vm.Content["warrantyOptions"]));
            await vm.LogoutAsync();
            await vm.LoginAsync("another-merchant", "synthetic");
            Check(vm.WarrantyOptionCount == 0 && vm.SelectedWarrantyIndex == -1 && !vm.HasPending);
        });
    }

    static async Task StartDraft(MerchantViewModel vm)
    {
        await vm.LoginAsync("merchant", "synthetic");
        await vm.SelectBranchAsync(vm.Branches.Single());
        vm.NewDraft();
        StateTests.Fill(vm);
    }
}
