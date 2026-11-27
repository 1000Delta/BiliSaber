namespace BiliSaber.Core;

public static class MirrorQrVisibility
{
    public static bool ShouldShow(bool loginActive,bool hasCode,bool signedIn,bool managementOpen,bool interactive)
        =>loginActive&&hasCode&&!signedIn&&managementOpen&&interactive;
}
