using System.Windows;
using System.Windows.Controls;
using Maqtoop.Desktop.Core;
using Microsoft.Win32;

namespace Maqtoop.Admin;
public partial class MainWindow : Window
{
 public AdminViewModel ViewModel { get; private set; }
 readonly bool ownsConfiguration;
 bool ready, closing;
 public MainWindow(AdminViewModel? viewModel=null)
 {
  ownsConfiguration=viewModel==null;
  ViewModel=viewModel ?? Create(Environment.GetEnvironmentVariable("MAQTOOP_API_URL")??"http://127.0.0.1:3000");
  InitializeComponent();DataContext=ViewModel;EndpointInput.Text=ViewModel.Guard.Api.BaseUri.ToString();Subscribe();ready=true;
  Deactivated+=(_,_)=>{if(closing)return;PasswordInput.Clear();ReasonInput.Clear();ViewModel.Suspend();};
  Activated+=async(_,_)=>{if(!closing && ViewModel.Guard.IsSuspended)await ViewModel.ResumeAsync();};
  StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)ViewModel.Suspend();};
  SystemEvents.SessionSwitch+=SessionSwitch;
  Closed+=(_,_)=>{closing=true;SystemEvents.SessionSwitch-=SessionSwitch;ViewModel.Dispose();};
 }
 static AdminViewModel Create(string address) {
  if(System.Threading.SynchronizationContext.Current==null)System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
  return new(new SessionGuard(new CatalogApi(new Uri(address)),"admin"));
 }
 void Subscribe()=>ViewModel.PropertyChanged+=(_,_)=>{if(!ViewModel.Guard.IsActive){PasswordInput.Clear();ReasonInput.Clear();LoginInput.Clear();QueryInput.Clear();MerchantQuery.Clear();BranchQuery.Clear();StateInput.SelectedIndex=0;}};
 void SessionSwitch(object sender,SessionSwitchEventArgs e){if(e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff)Dispatcher.Invoke(()=>{PasswordInput.Clear();ReasonInput.Clear();ViewModel.Suspend();});}
 async void LoginClick(object sender,RoutedEventArgs e){var password=PasswordInput.Password;PasswordInput.Clear();await ViewModel.LoginAsync(LoginInput.Text.Trim(),password);}
 void ConfigureClick(object sender,RoutedEventArgs e){if(!ownsConfiguration||ViewModel.SignedIn)return;try{var next=Create(EndpointInput.Text.Trim());ViewModel.Dispose();ViewModel=next;DataContext=next;Subscribe();}catch(Exception){MessageBox.Show(this,"استخدم عنوان HTTPS صالحًا أو خادمًا محليًا.","عنوان الخادم");}}
 async void LogoutClick(object sender,RoutedEventArgs e){ReasonInput.Clear();PasswordInput.Clear();await ViewModel.LogoutAsync();}
 async void RefreshClick(object sender,RoutedEventArgs e)=>await ViewModel.RefreshAsync();
 async void ResumeClick(object sender,RoutedEventArgs e)=>await ViewModel.ResumeAsync();
 async void SearchClick(object sender,RoutedEventArgs e)=>await ViewModel.SearchDraftsAsync(QueryInput.Text.Trim());
 async void StateFilterChanged(object sender,SelectionChangedEventArgs e){if(ready && StateInput.SelectedItem is ComboBoxItem i)await ViewModel.SetStateFilterAsync(i.Tag?.ToString());}
 async void MerchantChanged(object sender,SelectionChangedEventArgs e){if(ready && MerchantInput.SelectedItem is OptionItem m && m.Id!=ViewModel.SelectedMerchant?.Id)await ViewModel.SelectMerchantAsync(m);}
 async void BranchChanged(object sender,SelectionChangedEventArgs e){if(ready && BranchInput.SelectedItem is OptionItem b && b.Id!=ViewModel.SelectedBranch?.Id)await ViewModel.SelectBranchAsync(b);}
 async void ClearMerchantClick(object sender,RoutedEventArgs e){MerchantInput.SelectedItem=null;await ViewModel.SelectMerchantAsync(null);}
 async void ClearBranchClick(object sender,RoutedEventArgs e){BranchInput.SelectedItem=null;await ViewModel.SelectBranchAsync(null);}
 async void MerchantSearchClick(object sender,RoutedEventArgs e)=>await ViewModel.LoadMerchantsAsync(q:MerchantQuery.Text.Trim());
 async void BranchSearchClick(object sender,RoutedEventArgs e)=>await ViewModel.LoadBranchesAsync(q:BranchQuery.Text.Trim());
 async void MoreMerchantsClick(object sender,RoutedEventArgs e)=>await ViewModel.LoadMerchantsAsync(true);
 async void MoreBranchesClick(object sender,RoutedEventArgs e)=>await ViewModel.LoadBranchesAsync(true);
 async void MoreDraftsClick(object sender,RoutedEventArgs e)=>await ViewModel.LoadDraftsAsync(true);
 async void OpenClick(object sender,RoutedEventArgs e){if(((Button)sender).Tag is Draft d){ReasonInput.Clear();await ViewModel.OpenDraftAsync(d);}}
 async void ReloadClick(object sender,RoutedEventArgs e){ReasonInput.Clear();await ViewModel.ReloadDetailAsync();}
 async void RevisionClick(object sender,RoutedEventArgs e){if(((Button)sender).Tag is int n)await ViewModel.OpenRevisionAsync(n);}
 async void MoreRevisionsClick(object sender,RoutedEventArgs e)=>await ViewModel.LoadRevisionsAsync(true);
 async void CompareClick(object sender,RoutedEventArgs e){if(FromRevision.SelectedItem is RevisionRecord f && ToRevision.SelectedItem is RevisionRecord t)await ViewModel.CompareAsync(f.Revision,t.Revision);}
 void PreviewChangesClick(object sender,RoutedEventArgs e)=>ViewModel.PrepareDecision("request_changes",ReasonInput.Text);
 void PreviewRejectClick(object sender,RoutedEventArgs e)=>ViewModel.PrepareDecision("reject",ReasonInput.Text);
 void CancelPreviewClick(object sender,RoutedEventArgs e)=>ViewModel.CancelPreview();
 async void ConfirmClick(object sender,RoutedEventArgs e){ReasonInput.Clear();await ViewModel.ConfirmDecisionAsync();}
 async void RetryClick(object sender,RoutedEventArgs e)=>await ViewModel.RetryDecisionAsync();
 void WarrantyOptionChanged(object sender, SelectionChangedEventArgs e)
 {
  if (ready && ((ComboBox)sender).SelectedItem is WarrantyReviewOption option && option != ViewModel.SelectedWarrantyOption)
   ViewModel.SelectWarrantyOption(option.Index);
 }
 void PreviewWarrantyClick(object sender, RoutedEventArgs e) => ViewModel.PrepareWarrantyApproval();
 void CancelWarrantyClick(object sender, RoutedEventArgs e) => ViewModel.CancelWarrantyPreview();
 async void ConfirmWarrantyClick(object sender, RoutedEventArgs e) => await ViewModel.ConfirmWarrantyApprovalAsync();
 async void RetryWarrantyClick(object sender, RoutedEventArgs e) => await ViewModel.RetryWarrantyApprovalAsync();
}
