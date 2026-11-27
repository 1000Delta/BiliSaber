using System.IO.Compression;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BiliSaber.Core;

public sealed class DanmakuPacket
{
    public uint Operation { get; } public byte[] Body { get; }
    public DanmakuPacket(uint operation,byte[] body) { Operation=operation; Body=body; }
}
public static class DanmakuProtocol
{
    public const int MaximumBytes=4*1024*1024;
    public const int RequestedVersion=2;
    private static uint U32(byte[] bytes,int i)=>(uint)((uint)bytes[i]<<24 | (uint)bytes[i+1]<<16 | (uint)bytes[i+2]<<8 | bytes[i+3]);
    private static int U16(byte[] bytes,int i)=>bytes[i]<<8 | bytes[i+1];
    private static void Put32(byte[] bytes,int i,uint value) { bytes[i]=(byte)(value>>24); bytes[i+1]=(byte)(value>>16); bytes[i+2]=(byte)(value>>8); bytes[i+3]=(byte)value; }
    public static byte[] Encode(uint operation,byte[] body)
    {
        var packet=new byte[16+body.Length]; Put32(packet,0,(uint)packet.Length); packet[5]=16; packet[7]=1; Put32(packet,8,operation); Put32(packet,12,1);
        Buffer.BlockCopy(body,0,packet,16,body.Length); return packet;
    }
    public static List<DanmakuPacket> Decode(byte[] data)
    {
        var result=new List<DanmakuPacket>(); int budget=MaximumBytes; DecodeInto(data,result,0,ref budget); return result;
    }
    private static void DecodeInto(byte[] data,List<DanmakuPacket> result,int depth,ref int budget)
    {
        if(depth>4 || data.Length>MaximumBytes) throw new InvalidDataException("弹幕数据超出限制");
        int offset=0;
        while(offset<data.Length)
        {
            if(data.Length-offset<16) throw new InvalidDataException("弹幕数据头不完整");
            uint length=U32(data,offset); int header=U16(data,offset+4), version=U16(data,offset+6); uint operation=U32(data,offset+8);
            if(length<header || header<16 || length>data.Length-offset) throw new InvalidDataException("弹幕数据长度无效");
            var body=new byte[(int)length-header]; Buffer.BlockCopy(data,offset+header,body,0,body.Length);
            if(version==2)
            {
                if(body.Length<6 || (body[0]&15)!=8 || (body[0]>>4)>7 || ((body[0]<<8)+body[1])%31!=0 || (body[1]&32)!=0) throw new InvalidDataException("zlib 数据头无效");
                using var input=new MemoryStream(body,2,body.Length-6);
                using var decoder=new DeflateStream(input,CompressionMode.Decompress);
                var decoded=ReadLimited(decoder,ref budget);
                uint a=1,b=0; foreach(byte value in decoded) { a=(a+value)%65521; b=(b+a)%65521; }
                if((b<<16|a)!=U32(body,body.Length-4)) throw new InvalidDataException("zlib 校验失败");
                DecodeInto(decoded,result,depth+1,ref budget);
            }
#if NET6_0_OR_GREATER
            else if(version==3)
            {
                using var input=new MemoryStream(body); using var decoder=new BrotliStream(input,CompressionMode.Decompress);
                DecodeInto(ReadLimited(decoder,ref budget),result,depth+1,ref budget);
            }
#endif
            else if(version==0 || version==1)
            {
                if(result.Count>=4096) throw new InvalidDataException("弹幕批次数量过多");
                result.Add(new DanmakuPacket(operation,body));
            }
            else throw new InvalidDataException("服务器返回未协商的压缩版本");
            offset+=(int)length;
        }
    }
    private static byte[] ReadLimited(Stream decoder,ref int budget)
    {
        using var output=new MemoryStream(); var buffer=new byte[8192]; int read;
        while((read=decoder.Read(buffer,0,buffer.Length))!=0)
        { budget-=read; if(budget<0) throw new InvalidDataException("弹幕解压超出限制"); output.Write(buffer,0,read); }
        return output.ToArray();
    }
    public static ChatMessage? ParseMessage(JObject json,long roomId,long receivedAt)
    {
        if(!((string?)json["cmd"]??"").StartsWith("DANMU_MSG",StringComparison.Ordinal) || !(json["info"] is JArray info) || info.Count<3 || !(info[2] is JArray user) || user.Count<2) return null;
        var message=new ChatMessage { RoomId=roomId,SenderId=(long?)user[0]??0,SenderName=(string?)user[1]??"",Text=(string?)info[1]??"",TimestampMs=receivedAt };
        if(info[0] is JArray meta)
        {
            if(meta.Count>4 && long.TryParse(meta[4].ToString(),out long stamp) && stamp>0) message.TimestampMs=stamp<100_000_000_000?stamp*1000:stamp;
            if(meta.Count>15 && meta[15] is JObject extraHolder && extraHolder["extra"]?.Type==JTokenType.String)
            { try { message.MessageId=(string?)JObject.Parse((string)extraHolder["extra"]!)["id_str"]??""; } catch(JsonException) { } }
        }
        return message;
    }
}
