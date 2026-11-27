using System;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ProxyGuard {
// Single writer per direction. Rename publishes a complete record. At most eight
// records per direction are outstanding, including when the consumer stalls.
public sealed class Mail:Stream {
    readonly string dir,id,tx,rx;readonly Func<bool> live;
    int sent,received,closed,offset; byte[] current;
    public Mail(string dir,string id,bool guest,Func<bool> live){
        this.dir=dir;this.id=Guid.ParseExact(id,"N").ToString("N");this.live=live;
        tx=guest?"g":"h";rx=guest?"h":"g";
    }
    string PathFor(string suffix){return Path.Combine(dir,id+"."+suffix);}
    void Check(){if(closed!=0||!live())throw new IOException("Канал закрыт.");}
    public static void Publish(string file,byte[] b,int off,int n) {
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(b,off,n);}
        File.Move(tmp,file);
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
    [StructLayout(LayoutKind.Sequential)]struct Tag {public uint Attributes,ReparseTag;}
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetFileInformationByHandleEx(SafeFileHandle h,int kind,out Tag tag,uint size);
    public static byte[] Load(string file,int limit){
        // Inspect the open handle. A guest rename cannot swap in a symlink after validation.
        using(var handle=CreateFile(file,0x80000000,1,IntPtr.Zero,3,0x00200000,IntPtr.Zero)){
            Tag tag;if(handle.IsInvalid||!GetFileInformationByHandleEx(handle,9,out tag,8)||(tag.Attributes&0x410)!=0)throw new IOException("Unexpected mailbox file type");
            using(var f=new FileStream(handle,FileAccess.Read)){
            if(f.Length>limit)throw new IOException("Record limit");return Wire.Take(f,(int)f.Length);}
        }
    }
    public override int Read(byte[] b,int off,int n){
        if(n==0)return 0;
        while(current==null){Check();string path=PathFor(rx+received);
            if(File.Exists(path)){current=Load(path,65536);File.Delete(path);received++;offset=0;break;}
            if(File.Exists(PathFor(rx+"end"))&&!File.Exists(path))return 0;Thread.Sleep(10);
        }
        int take=Math.Min(n,current.Length-offset);Buffer.BlockCopy(current,offset,b,off,take);offset+=take;
        if(offset==current.Length)current=null;return take;
    }
    public override void Write(byte[] b,int off,int n){
        while(n>0){Check();while(sent>=8&&File.Exists(PathFor(tx+(sent-8)))){Check();if(File.Exists(PathFor(rx+"end")))throw new EndOfStreamException();Thread.Sleep(10);}
            int len=Math.Min(65536,n);Publish(PathFor(tx+sent),b,off,len);sent++;off+=len;n-=len;
        }
    }
    protected override void Dispose(bool disposing){if(Interlocked.Exchange(ref closed,1)==0)try{Publish(PathFor(tx+"end"),new byte[0],0,0);}catch{}base.Dispose(disposing);}
    public override void Flush(){} public override bool CanRead{get{return true;}}public override bool CanWrite{get{return true;}}public override bool CanSeek{get{return false;}}
    public override long Length{get{throw new NotSupportedException();}}public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}
    public override long Seek(long p,SeekOrigin o){throw new NotSupportedException();}public override void SetLength(long l){throw new NotSupportedException();}
}
}
