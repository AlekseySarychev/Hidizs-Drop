using System;
using System.IO;
using System.Net;
using System.Text;
using System.Linq;
using System.Threading;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Drop {
public sealed class Card {
    public readonly string Address;
    public string Folder {get;private set;}
    readonly CancellationToken token;
    public Card(string address,string path,CancellationToken cancel) {
        address=Regex.Replace(address.Trim(),@"^http://","",RegexOptions.IgnoreCase).TrimEnd('/');
        var parts=address.Split(':');
        if(parts.Length>2||!Regex.IsMatch(parts[0],@"^(?:[0-9]{1,3}\.){3}[0-9]{1,3}$"))
            throw new ArgumentException("Введите локальный IPv4 и порт с экрана плеера.");
        var ip=parts[0].Split('.').Select(n=>Int32.Parse(n,CultureInfo.InvariantCulture)).ToArray();
        int port=4399;
        if(ip.Any(x=>x>255)||!(ip[0]==10 || ip[0]==127 || (ip[0]==172&&ip[1]>=16&&ip[1]<=31) || (ip[0]==192&&ip[1]==168))||
            (parts.Length==2&&(!Int32.TryParse(parts[1],out port)||port<1||port>65535)))throw new ArgumentException("Нужен частный IPv4 и допустимый порт.");
        Address="http://"+String.Join(".",ip)+":"+port;
        if (!Regex.IsMatch(path,@"^/(data/)?mnt/sd_[0-9]+(/[^/\\\p{C}""?*<>|:]+)*/?\z")||
            path.Split('/').Any(s=>s=="."||s==".."))throw new ArgumentException("Проверьте путь на microSD.");
        Folder=path.TrimEnd('/')+"/";
        token=cancel;
    }
    HttpWebRequest Open(string endpoint,string path) {
        token.ThrowIfCancellationRequested();
        var req=(HttpWebRequest)WebRequest.Create(Address+"/"+endpoint+"?path="+Uri.EscapeDataString(path));
        req.AllowAutoRedirect=false;req.Proxy=null;req.KeepAlive=false;req.Timeout=15000;
        req.ReadWriteTimeout=30000;req.ServicePoint.Expect100Continue=false;
        return req;
    }
    static Stream Body(WebResponse response){
        int code=(int)((HttpWebResponse)response).StatusCode;
        if(code<200||code>=300)throw new IOException("HTTP "+code);
        return response.GetResponseStream();
    }
    List<Dictionary<string,object>> Entries(string path){
        var req=Open("list",path);
        using(token.Register(req.Abort))
        using(var response=req.GetResponse())
        using(var src=Body(response))
        using(var buf=new MemoryStream()){
            var chunk=new byte[16384];int n;
            while((n=src.Read(chunk,0,chunk.Length))>0){
                if(buf.Length+n>2097152)throw new IOException("Слишком большой список файлов.");
                buf.Write(chunk,0,n);
            }
            var json=new JavaScriptSerializer {RecursionLimit=12};
            object data=json.DeserializeObject(Encoding.UTF8.GetString(buf.ToArray()));
            var wrap=data as Dictionary<string,object>;
            if(wrap!=null&&!wrap.TryGetValue("files",out data))wrap.TryGetValue("list",out data);
            var array=data as object[];
            if(array==null||array.Any(x=>!(x is Dictionary<string,object>)))throw new IOException("Не удалось прочитать список HiBy.");
            return array.Cast<Dictionary<string,object>>().ToList();
        }
    }
    public Dictionary<string,long> List(){
        var result=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in Entries(Folder)){
            object name,size;long bytes;
            if(!row.TryGetValue("name",out name)||!(name is string)||String.IsNullOrEmpty((string)name))
                throw new IOException("Нет имени в ответе плеера.");
            result[(string)name]=row.TryGetValue("size",out size)&&Int64.TryParse(Convert.ToString(size),out bytes)?bytes:-1;
        }
        return result;
    }
    public int Connect(){
        if(Folder.StartsWith("/mnt/")){
            var mount="/data/mnt/"+Folder.Split('/')[2]+"/";
            try {
                if(Entries("/data/mnt/").Any(r=>r.ContainsKey("path")&&Convert.ToString(r["path"])==mount))Folder="/data"+Folder;
            }catch(WebException){}catch(IOException){}catch(ArgumentException){}
        }
        return List().Count;
    }
    string Digest(Stream input,long size){
        using(var hash=SHA256.Create()){
            var buf=new byte[131072];int n;long read=0;
            while((n=input.Read(buf,0,buf.Length))>0){
                token.ThrowIfCancellationRequested();read+=n;
                if(read>size)throw new IOException("Размер копии больше ожидаемого.");
                hash.TransformBlock(buf,0,n,buf,0);
            }
            if(read!=size)throw new IOException("Получен неполный файл.");
            hash.TransformFinalBlock(buf,0,0);
            return BitConverter.ToString(hash.Hash).Replace("-","");
        }
    }
    string Remote(string name,long size){
        var req=Open("download",Folder+name);
        using(token.Register(req.Abort))
        using(var res=req.GetResponse())
        using(var src=Body(res))return Digest(src,size);
    }
    public string Send(string file,Action<double,string> progress){
        file=Library.Local(file);
        if(!Library.Audio(file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("Нужен локальный аудиофайл.");
        string name=Path.GetFileName(file);
        if(Regex.IsMatch(name,@"[\p{C}""]"))throw new IOException("Недопустимое имя файла.");
        using(var src=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
            long size=src.Length;
            if(size==0)throw new IOException("Пустой файл.");
            progress(0,"Сверяем файлы");
            var digest=Digest(src,size);src.Position=0;
            var files=List();
            if(files.ContainsKey(name)){
                if(files[name]==size&&Remote(name,size)==digest)return "Уже на плеере";
                name=Path.GetFileNameWithoutExtension(name)+"__"+digest.Substring(0,10)+Path.GetExtension(name);
                if(files.ContainsKey(name)){
                    if(files[name]==size&&Remote(name,size)==digest)return "Уже на плеере";
                    throw new IOException("Совпадение имён. Выберите другую папку.");
                }
            }
            string boundary="Drop"+Guid.NewGuid().ToString("N");
            var before=Encoding.UTF8.GetBytes("--"+boundary+"\r\nContent-Disposition: form-data; name=\"path\"\r\n\r\n"+Folder+"\r\n--"+boundary+"\r\nContent-Disposition: form-data; name=\"files[]\"; filename=\""+name+"\"\r\nContent-Type: application/octet-stream\r\n\r\n");
            var after=Encoding.ASCII.GetBytes("\r\n--"+boundary+"--\r\n");
            var req=Open("upload",Folder);req.Method="POST";req.Timeout=300000;
            req.ContentType="multipart/form-data; boundary="+boundary;
            req.AllowWriteStreamBuffering=false;req.ContentLength=before.Length+size+after.Length;
            using(token.Register(req.Abort)){
                using(var dst=req.GetRequestStream()){
                    dst.Write(before,0,before.Length);
                    var buf=new byte[131072];int n;int last=-1;
                    while((n=src.Read(buf,0,buf.Length))>0){
                        token.ThrowIfCancellationRequested();dst.Write(buf,0,n);
                        int pct=(int)(90.0*src.Position/size);
                        if(pct!=last){progress(pct/100.0,"Передаём");last=pct;}
                    }
                    dst.Write(after,0,after.Length);
                }
                using(var res=req.GetResponse())using(Body(res)){}
            }
            progress(.92,"Проверяем SHA-256");
            long remote;
            if(!List().TryGetValue(name,out remote)||remote!=size||Remote(name,size)!=digest)
                throw new IOException("Проверка копии не пройдена. Оригинал сохранён.");
            progress(1,"Проверено");
            return "Проверено";
        }
    }
}
}
