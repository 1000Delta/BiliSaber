using HMUI;

namespace BiliSaber;

internal sealed class ManagementViewController:ViewController
{
    internal ChatPanel Owner=null!;
    private int layoutPasses;
    protected override void DidActivate(bool firstActivation,bool addedToHierarchy,bool screenSystemEnabling) { Owner.SetManagementVisible(true); layoutPasses=2; }
    private void LateUpdate() { if(layoutPasses>0) { layoutPasses--; Owner.RefreshManagementLayout(); } }
    protected override void DidDeactivate(bool removedFromHierarchy,bool screenSystemDisabling)=>Owner.SetManagementVisible(false);
    protected override void OnDestroy() { if(Owner!=null) Owner.SetManagementVisible(false); base.OnDestroy(); }
}
