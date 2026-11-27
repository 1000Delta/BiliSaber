using System.Reflection;
using HarmonyLib;
using HMUI;

namespace BiliSaber;

// Use HMUI's side-screen API only. Never start a child-flow/global menu transition.
internal static class LeftPanelNavigation
{
    private static readonly FieldInfo Left=AccessTools.Field(typeof(FlowCoordinator),"_leftScreenViewController");
    private static readonly MethodInfo SetLeft=AccessTools.Method(typeof(FlowCoordinator),"SetLeftScreenViewController");
    internal static ViewController? Current(FlowCoordinator owner)=>(ViewController?)Left.GetValue(owner);
    internal static void Show(FlowCoordinator owner,ViewController? view)=>SetLeft.Invoke(owner,new object?[]{view,ViewController.AnimationType.None});
}
