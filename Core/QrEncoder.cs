using System.Collections;
using System.Reflection;

namespace BiliSaber.Core;

public static class QrEncoder
{
    private static readonly Lazy<Assembly> Library=new Lazy<Assembly>(()=>{
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("BiliSaber.QRCoder.dll")??throw new InvalidDataException("缺少内置二维码组件");
        using var memory=new MemoryStream(); stream.CopyTo(memory); return Assembly.Load(memory.ToArray());
    });
    public static bool[][] Encode(string text)
    {
        var generator=Library.Value.GetType("QRCoder.QRCodeGenerator",true)!;
        var method=generator.GetMethods(BindingFlags.Public|BindingFlags.Static).Single(m=>m.Name=="GenerateQrCode" && m.GetParameters().Length==6 && m.GetParameters()[0].ParameterType==typeof(string));
        var parameters=method.GetParameters(); object[] args=new object[6]; args[0]=text; args[1]=Enum.Parse(parameters[1].ParameterType,"M");
        for(int i=2;i<args.Length;i++) args[i]=parameters[i].ParameterType.IsEnum?Enum.ToObject(parameters[i].ParameterType,parameters[i].DefaultValue!):parameters[i].DefaultValue!;
        object data=method.Invoke(null,args)!;
        try { return ((IEnumerable)data.GetType().GetProperty("ModuleMatrix")!.GetValue(data,null)!).Cast<BitArray>().Select(row=>row.Cast<bool>().ToArray()).ToArray(); }
        finally { (data as IDisposable)?.Dispose(); }
    }
}
