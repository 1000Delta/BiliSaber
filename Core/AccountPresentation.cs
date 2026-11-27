namespace BiliSaber.Core;

public static class AccountPresentation
{
    public static string Format(StateSnapshot state)
    {
        if(!state.SignedIn) return "尚未登录 B站账号\n请点击下方“扫码登录”";
        string room=state.RoomId>0?state.RoomId.ToString():state.LiveStatus=="NoRoom"?"未开通":"识别中";
        string live=state.LiveStatus switch { "Live"=>"直播中", "Offline"=>"未开播", "Round"=>"轮播中", "NoRoom"=>"尚无直播间", _=>"检测中" };
        return "昵称："+state.DisplayName+"\nUID："+state.UserId+"\n直播间："+room+"\n状态："+live;
    }
}
