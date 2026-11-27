using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Newtonsoft.Json;

namespace BiliSaber.Core;

public sealed class CookieStore
{
    private readonly string path;
    public CookieStore(string directory) { path=Path.Combine(directory,"account.session"); }
    public bool Exists=>File.Exists(path);
    public void Save(IEnumerable<Cookie> cookies)
    {
        var saved=cookies.Where(c=>IsBiliDomain(c.Domain) && !c.Expired).Select(c=>new SavedCookie{Name=c.Name,Value=c.Value,Domain=c.Domain,Path=c.Path,Expires=c.Expires,Secure=c.Secure,HttpOnly=c.HttpOnly}).ToArray();
        byte[] plain=Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(saved));
        try
        {
            byte[] encrypted=Transform(plain,true); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp=path+".tmp"; File.WriteAllBytes(temp,encrypted);
            if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
        }
        finally { Array.Clear(plain,0,plain.Length); }
    }
    public void Load(CookieContainer container)
    {
        if(!Exists) return;
        byte[] plain=Transform(File.ReadAllBytes(path),false);
        try
        {
            foreach(var c in JsonConvert.DeserializeObject<SavedCookie[]>(Encoding.UTF8.GetString(plain))??Array.Empty<SavedCookie>())
                if(IsBiliDomain(c.Domain) && (c.Expires==DateTime.MinValue || c.Expires.ToUniversalTime()>DateTime.UtcNow))
                    container.Add(new Cookie(c.Name,c.Value,c.Path,c.Domain){Expires=c.Expires,Secure=c.Secure,HttpOnly=c.HttpOnly});
        }
        finally { Array.Clear(plain,0,plain.Length); }
    }
    public void Delete() { if(Exists) File.Delete(path); }
    private static bool IsBiliDomain(string domain)=>domain.TrimStart('.').Equals("bilibili.com",StringComparison.OrdinalIgnoreCase) || domain.EndsWith(".bilibili.com",StringComparison.OrdinalIgnoreCase);
    public sealed class SavedCookie
    {
        public string Name {get;set;}=""; public string Value {get;set;}=""; public string Domain {get;set;}=""; public string Path {get;set;}="/";
        public DateTime Expires {get;set;} public bool Secure {get;set;} public bool HttpOnly {get;set;}
    }
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Length; public IntPtr Data; }
    [DllImport("crypt32.dll",SetLastError=true,CharSet=CharSet.Unicode)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input,string description,ref Blob entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("crypt32.dll",SetLastError=true,CharSet=CharSet.Unicode)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input,IntPtr description,ref Blob entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr pointer);
    private static byte[] Transform(byte[] data,bool encrypt)
    {
        byte[] entropyBytes=Encoding.UTF8.GetBytes("BiliSaber.session.v1");
        var input=new Blob{Length=data.Length,Data=Marshal.AllocHGlobal(data.Length)};
        var entropy=new Blob{Length=entropyBytes.Length,Data=Marshal.AllocHGlobal(entropyBytes.Length)};
        Blob output=default;
        try
        {
            Marshal.Copy(data,0,input.Data,data.Length); Marshal.Copy(entropyBytes,0,entropy.Data,entropyBytes.Length);
            bool ok=encrypt?CryptProtectData(ref input,"BiliSaber",ref entropy,IntPtr.Zero,IntPtr.Zero,1,out output):CryptUnprotectData(ref input,IntPtr.Zero,ref entropy,IntPtr.Zero,IntPtr.Zero,1,out output);
            if(!ok) throw new Win32Exception(Marshal.GetLastWin32Error(),"无法读取当前 Windows 用户的登录凭据");
            var result=new byte[output.Length]; Marshal.Copy(output.Data,result,0,result.Length); return result;
        }
        finally
        {
            for(int i=0;i<input.Length;i++) Marshal.WriteByte(input.Data,i,0);
            Marshal.FreeHGlobal(input.Data); Marshal.FreeHGlobal(entropy.Data);
            if(output.Data!=IntPtr.Zero) { for(int i=0;i<output.Length;i++) Marshal.WriteByte(output.Data,i,0); LocalFree(output.Data); }
        }
    }
}
