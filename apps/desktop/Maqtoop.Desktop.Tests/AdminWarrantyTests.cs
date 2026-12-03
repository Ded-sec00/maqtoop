using System.Text.Json.Nodes;
using Maqtoop.Admin;
using Maqtoop.Desktop.Core;
using static Maqtoop.Desktop.Tests.Program;

namespace Maqtoop.Desktop.Tests;

internal static class AdminWarrantyTests
{
    internal static async Task Run()
    {
        await Test("admin-warranty-displays-private-terms-and-approvals", "state", async () =>
        {
            var draft = Sample() with { WarrantyApprovals = [new(0, "53000.25", "private-reference")] };
            using var vm = await Open(Api(draft), draft);
            Check(vm.WarrantyOptions.Count == 2);
            vm.SelectWarrantyOption(0);
            var approved = vm.SelectedWarrantyOption!;
            Check(approved.Approval?.AgreementRef == "private-reference" && approved.Approval.SaleAmount == "53000.25");
            Check(!vm.CanEditWarranty && !vm.PrepareWarrantyApproval());
            vm.SelectWarrantyOption(1);
            var option = vm.SelectedWarrantyOption!;
            foreach (var term in new[] { "18", "شهر", "تغطية ثانية", "استثناء ثان", "مورد", "ضامن خاص ثان", "مطالبة ثانية", "بدء ثان", "بديل ثان" })
                Check(option.TermsText.Contains(term));
            Check(option.Approval == null && vm.CanEditWarranty);
        });

        await Test("admin-warranty-preview-sends-exact-choice-once", "state", async () =>
        {
            var draft = Sample();
            var api = Api(draft);
            var writes = new List<WriteIntent>();
            var reply = new TaskCompletionSource<Draft>(TaskCreationOptions.RunContinuationsAsynchronously);
            api.Write = (_, intent) => { writes.Add(intent); return reply.Task; };
            using var vm = await Open(api, draft);
            Edit(vm, 1, "123456789012345678.00000001", "  agreement-B  ");
            await vm.ConfirmWarrantyApprovalAsync();
            Check(writes.Count == 0 && vm.PrepareWarrantyApproval());
            var preview = vm.WarrantyPreview!;
            Check(preview.Option.Index == 1 && preview.Option.TermsText.Contains("ضامن خاص ثان"));
            Check(preview.Version == 4 && preview.Revision == 2 && preview.SaleAmount == "123456789012345678.00000001" && preview.AgreementRef == "agreement-B");
            var confirm = vm.ConfirmWarrantyApprovalAsync();
            await vm.ConfirmWarrantyApprovalAsync();
            await vm.RetryWarrantyApprovalAsync();
            var request = writes.Single();
            Check(request.Method == "POST" && request.Segments.SequenceEqual(new[] { "v1", "admin", "catalog", "submissions", "sample", "warranty-approvals" }));
            Check(JsonNode.DeepEquals(JsonNode.Parse(request.Body), JsonNode.Parse("""
                {"expectedVersion":4,"expectedRevision":2,"optionIndex":1,"saleAmount":"123456789012345678.00000001","agreementRef":"agreement-B"}
                """)));
            reply.SetResult(draft with { Version = 5, WarrantyApprovals = [new(1, "123456789012345678.00000001", "agreement-B")] });
            await confirm;
            Check(vm.Detail?.Version == 5 && vm.Detail.State == "pending_review" && vm.WarrantyOptions[1].Approval != null && vm.PendingWarrantyApproval == null);
            Check(vm.WarrantyPreview == null && vm.CanDecide && !vm.CanEditWarranty);
        });

        await Test("admin-warranty-edits-and-navigation-invalidate-preview", "state", async () =>
        {
            var draft = Sample();
            var api = Api(draft);
            var writes = 0;
            api.Write = (_, _) => { writes++; return Task.FromResult(draft); };
            using var vm = await Open(api, draft);
            Edit(vm);
            Check(vm.PrepareWarrantyApproval());
            vm.WarrantySaleAmount = "49002";
            Check(vm.WarrantyPreview == null && vm.PrepareWarrantyApproval());
            vm.WarrantyAgreementRef = "changed agreement";
            Check(vm.WarrantyPreview == null && vm.PrepareWarrantyApproval());
            vm.SelectWarrantyOption(1);
            Check(vm.WarrantyPreview == null && vm.WarrantyAgreementRef == "" && vm.WarrantySaleAmount == "");
            Edit(vm, 1);
            Check(vm.PrepareWarrantyApproval());
            Check(vm.PrepareDecision("request_changes", "synthetic revision") && vm.WarrantyPreview == null);
            Check(vm.PrepareWarrantyApproval() && !vm.HasPreview);
            await vm.OpenDraftAsync(draft with { Id = "other" });
            Check(vm.Detail?.Id == "other" && vm.WarrantyPreview == null && vm.WarrantyAgreementRef == "");
            await vm.ConfirmWarrantyApprovalAsync();
            Edit(vm);
            Check(vm.PrepareWarrantyApproval());
            await vm.SelectMerchantAsync(new("different", "Another test merchant"));
            await vm.ConfirmWarrantyApprovalAsync();
            Check(writes == 0 && vm.WarrantyOptions.Count == 0 && vm.WarrantyPreview == null && vm.WarrantySaleAmount == "");
        });

        await Test("admin-warranty-validation-rejects-incomplete-or-invalid-input", "state", async () =>
        {
            var draft = Sample();
            draft.Content["warrantyOptions"]![1]!.AsObject().Remove("replacementTerms");
            var api = Api(draft);
            using var vm = await Open(api, draft);
            Edit(vm, 1);
            Check(!vm.CanEditWarranty && !vm.PrepareWarrantyApproval());
            Edit(vm);
            foreach (var invalid in new[] { "0.00000000", "-4", "1e3", "01", "2.000000001", "1000000000000000000", "2,000" })
            {
                vm.WarrantySaleAmount = invalid;
                Check(!vm.PrepareWarrantyApproval() && vm.WarrantyPreview == null);
            }
            vm.WarrantySaleAmount = "0.00000001";
            foreach (var invalid in new[] { "  ", string.Concat(Enumerable.Repeat("😀", 201)) })
            {
                vm.WarrantyAgreementRef = invalid;
                Check(!vm.PrepareWarrantyApproval());
            }
            vm.WarrantyAgreementRef = string.Concat(Enumerable.Repeat("😀", 200));
            Check(vm.PrepareWarrantyApproval());
            draft.Content["warrantyOptions"]![0]!["coverage"] = "changed since preview";
            await vm.ConfirmWarrantyApprovalAsync();
            Check(vm.PendingWarrantyApproval == null && vm.WarrantyPreview == null);
            var legacy = draft with { Id = "legacy", Content = new() { ["proposedWarranty"] = "legacy free text" } };
            api.Detail = (_, _, _) => Task.FromResult(legacy);
            await vm.OpenDraftAsync(legacy);
            Check(vm.WarrantyOptions.Count == 0 && !vm.PrepareWarrantyApproval());
        });

        await Test("admin-warranty-ambiguous-retry-retains-exact-intent", "state", async () =>
        {
            var draft = Sample();
            var api = Api(draft);
            var calls = new List<WriteIntent>();
            api.Write = (_, intent) =>
            {
                calls.Add(intent);
                return calls.Count == 1
                    ? Task.FromException<Draft>(new ApiException(null, "TIMEOUT", "timeout"))
                    : Task.FromResult(draft with { Version = 5, WarrantyApprovals = [new(0, "49001.00000000", "agreement-A")] });
            };
            using var vm = await Open(api, draft);
            Edit(vm);
            Check(vm.PrepareWarrantyApproval());
            await vm.ConfirmWarrantyApprovalAsync();
            Check(vm.PendingWarrantyApproval != null && !vm.CanNavigate && !vm.CanEditWarranty);
            vm.WarrantySaleAmount = "8";
            Check(!vm.PrepareDecision("reject", "other action"));
            vm.Suspend();
            Check(vm.WarrantyPreview == null && vm.WarrantyOptions.Count == 0 && vm.WarrantyAgreementRef == "");
            var reread = new TaskCompletionSource<Draft>(TaskCreationOptions.RunContinuationsAsynchronously);
            api.Detail = (_, _, _) => reread.Task;
            var resume = vm.ResumeAsync();
            await vm.RetryWarrantyApprovalAsync();
            Check(calls.Count == 1);
            reread.SetResult(draft);
            await resume;
            await vm.RetryWarrantyApprovalAsync();
            Check(calls.Count == 2 && calls[0].Key == calls[1].Key && calls[0].Body == calls[1].Body && vm.WarrantyOptions[0].Approval != null);
        });

        await Test("admin-warranty-conflict-requires-reload", "state", async () =>
        {
            var draft = Sample();
            var api = Api(draft);
            var calls = new List<WriteIntent>();
            api.Write = (_, intent) =>
            {
                calls.Add(intent);
                return Task.FromException<Draft>(new ApiException(409, "CATALOG_VERSION_CONFLICT", "conflict"));
            };
            using var vm = await Open(api, draft);
            Edit(vm);
            Check(vm.PrepareWarrantyApproval());
            await vm.ConfirmWarrantyApprovalAsync();
            await vm.RetryWarrantyApprovalAsync();
            Check(calls.Count == 1 && vm.Conflict && vm.PendingWarrantyApproval == null && !vm.PrepareWarrantyApproval());
            api.Detail = (_, _, _) => Task.FromResult(draft with { Version = 6 });
            await vm.ReloadDetailAsync();
            Edit(vm);
            Check(vm.PrepareWarrantyApproval() && vm.WarrantyPreview?.Version == 6);
            await vm.ConfirmWarrantyApprovalAsync();
            Check(calls.Count == 2 && calls[0].Key != calls[1].Key);
        });

        await Test("admin-warranty-changed-revision-invalidates-pending-retry", "state", async () =>
        {
            var draft = Sample();
            var api = Api(draft);
            var writes = 0;
            api.Write = (_, _) => { writes++; return Task.FromException<Draft>(new ApiException(null, "TIMEOUT", "timeout")); };
            using var vm = await Open(api, draft);
            Edit(vm);
            Check(vm.PrepareWarrantyApproval());
            await vm.ConfirmWarrantyApprovalAsync();
            vm.Suspend();
            api.Detail = (_, _, _) => Task.FromResult(draft with { Version = 8, Revision = 3 });
            await vm.ResumeAsync();
            await vm.RetryWarrantyApprovalAsync();
            Check(writes == 1 && vm.PendingWarrantyApproval == null && vm.WarrantyPreview == null && vm.CanNavigate);
        });

        await Test("admin-warranty-late-response-cannot-cross-login", "state", async () =>
        {
            var draft = Sample();
            var api = Api(draft);
            var reply = new TaskCompletionSource<Draft>(TaskCreationOptions.RunContinuationsAsynchronously);
            api.Write = (_, _) => reply.Task;
            using var vm = await Open(api, draft);
            Edit(vm);
            Check(vm.PrepareWarrantyApproval());
            var confirming = vm.ConfirmWarrantyApprovalAsync();
            await vm.LogoutAsync();
            await vm.LoginAsync("other-admin", "test");
            reply.SetResult(draft with { Version = 5, WarrantyApprovals = [new(0, "49001", "agreement-A")] });
            await confirming;
            Check(vm.Guard.Current?.LoginName == "other-admin" && vm.Detail == null && vm.WarrantyOptions.Count == 0);
            Check(vm.PendingWarrantyApproval == null && vm.WarrantyPreview == null && vm.WarrantyAgreementRef == "");
        });
    }

    private static void Edit(AdminViewModel vm, int option = 0, string price = "49001", string reference = "agreement-A")
    {
        vm.SelectWarrantyOption(option);
        vm.WarrantySaleAmount = price;
        vm.WarrantyAgreementRef = reference;
    }

    private static async Task<AdminViewModel> Open(FakeApi api, Draft draft)
    {
        var vm = new AdminViewModel(new SessionGuard(api, "admin"));
        await vm.LoginAsync("test-admin", "test");
        await vm.OpenDraftAsync(draft);
        return vm;
    }

    private static FakeApi Api(Draft draft) => new()
    {
        Login = (user, _) => Task.FromResult(FakeApi.NewSession(user, "admin")),
        Me = token => Task.FromResult(new Identity(token, token, "admin")),
        Detail = (_, _, id) => Task.FromResult(draft with { Id = id })
    };

    private static Draft Sample() => new("sample", "branch", "pending_review", 4, 2, JsonNode.Parse("""
        {"warrantyOptions":[
            {"duration":12,"unit":"day","coverage":"تغطية أولى","exclusions":"استثناء أول","guarantorKind":"agent","guarantorName":"ضامن خاص أول","claimProcedure":"مطالبة أولى","startTerms":"بدء أول","replacementTerms":"بديل أول"},
            {"duration":18,"unit":"month","coverage":"تغطية ثانية","exclusions":"استثناء ثان","guarantorKind":"supplier","guarantorName":"ضامن خاص ثان","claimProcedure":"مطالبة ثانية","startTerms":"بدء ثان","replacementTerms":"بديل ثان"}
        ]}
        """)!.AsObject(), [], "merchant");
}
