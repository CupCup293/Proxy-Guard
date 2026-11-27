using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ProxyGuard {
[DataContract]public sealed class ReleaseAsset {
    [DataMember]public string name, digest, state;
    [DataMember]public long size;
}
[DataContract]public sealed class Release {
    [DataMember]public string tag_name;
    [DataMember]public bool draft;
    [DataMember]public ReleaseAsset[] assets;
    public Version Number {
        get{Version v;return tag_name!=null&&Regex.IsMatch(tag_name,@"^v[0-9]+\.[0-9]+\.[0-9]+\z")&&Version.TryParse(tag_name.Substring(1),out v)?v:null;}
    }
    public ReleaseAsset Installer {get{return (assets??new ReleaseAsset[0]).FirstOrDefault(a=>a!=null&&a.name==Releases.FileName&&a.state=="uploaded"&&a.size>0&&a.size<=67108864&&a.digest!=null&&Regex.IsMatch(a.digest,@"^sha256:[0-9a-f]{64}\z"));}}
}
public static class Releases {
    public const string FileName="ProxyGuard-Setup-x64.exe";
    public static readonly Version Current=new Version(BuildInfo.Version);
    const string Api="https://api.github.com/repos/CupCup293/Proxy-Guard/releases?per_page=50";
    const string Download="https://github.com/CupCup293/Proxy-Guard/releases/download/";
    static Stream Open(string url){
        var r=(HttpWebRequest)WebRequest.Create(url);r.UserAgent="ProxyGuard/"+BuildInfo.Version;
        r.Timeout=20000;r.ReadWriteTimeout=20000;r.AutomaticDecompression=DecompressionMethods.GZip;
        return r.GetResponse().GetResponseStream();
    }
    public static Release Select(Release[] list,Version current){
        return list.Where(r=>r!=null&&!r.draft&&r.Number!=null&&r.Number>current&&r.Installer!=null).OrderByDescending(r=>r.Number).FirstOrDefault();
    }
    public static Release Check(){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        using(var s=Open(Api))using(var m=new MemoryStream()){
            Copy(s,m,4*1024*1024);m.Position=0;
            return Select((Release[])new DataContractJsonSerializer(typeof(Release[])).ReadObject(m),Current);
        }
    }
    static void Copy(Stream input,Stream output,long limit){
        var b=new byte[32768];long length=0;int n;
        while((n=input.Read(b,0,b.Length))>0){length+=n;if(length>limit)throw new IOException("Превышен размер загрузки.");output.Write(b,0,n);}
    }
    public static void Verify(Stream file, ReleaseAsset asset){
        using(var hash=SHA256.Create()){
            var digest="sha256:"+BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant();
            if(file.Length!=asset.size||digest!=asset.digest)throw new IOException("Проверка SHA-256 установщика не пройдена.");
        }
    }
    public static void DownloadVerified(Release release,string path){
        var asset=release.Installer;
        using(var remote=Open(Download+release.tag_name+"/"+FileName))
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
            Copy(remote,file,asset.size);file.Position=0;Verify(file,asset);
        }
    }
}
}
