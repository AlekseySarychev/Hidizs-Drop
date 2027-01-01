using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Drop {
public sealed class Song {
    public string PathName {get;set;}
    public string Title {get;set;}
    public string Album {get;set;}
    public string Type {get;set;}
    public string Size {get;set;}
    public string Number {get;set;}
}
public static class Library {
    public static bool Audio(string name) {
        return Regex.IsMatch(name, @"\.(wav|mp3|wma|flac|m4a|aac|ogg|opus|ape|dsf|alac|aiff?)\z", RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }
    public static string Local(string raw) {
        if (String.IsNullOrWhiteSpace(raw) || !Regex.IsMatch(raw,@"^[A-Za-z]:[\\/]") || raw.IndexOf(':',2)>=0)
            throw new ArgumentException("Выберите локальный путь с буквой диска.");
        string path=Path.GetFullPath(raw);
        if(new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Network)
            throw new IOException("Сетевые диски не поддерживаются.");
        return path;
    }
    public static List<Song> Scan(string folder, out int skipped) {
        string root=Local(folder);
        if(!Directory.Exists(root))throw new DirectoryNotFoundException("Папка недоступна.");
        var queue=new Stack<string>(); queue.Push(root);
        var songs=new List<Song>(); skipped=0;
        while(queue.Count>0) {
            var dir=new DirectoryInfo(queue.Pop());
            try {
                if((dir.Attributes & FileAttributes.ReparsePoint)!=0){skipped++;continue;}
                foreach(var f in dir.EnumerateFiles()) {
                    if(!Audio(f.Name) || (f.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Hidden))!=0 || f.Length==0)continue;
                    songs.Add(new Song{PathName=f.FullName,Title=Path.GetFileNameWithoutExtension(f.Name),
                        Album=dir.FullName.Equals(root,StringComparison.OrdinalIgnoreCase)?dir.Name:dir.FullName.Substring(root.TrimEnd('\\').Length+1),
                        Type=f.Extension.Substring(1).ToUpperInvariant(),Size=(f.Length/1048576d).ToString("0.0")+" МБ"});
                }
                foreach(var sub in dir.EnumerateDirectories())
                    if((sub.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))==0)queue.Push(sub.FullName);
            } catch(IOException){skipped++;} catch(UnauthorizedAccessException){skipped++;}
        }
        var result=songs.OrderBy(s=>s.Album,StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(s=>Regex.Replace(s.Title,@"[0-9]+",m=>m.Value.PadLeft(14,'0')),StringComparer.CurrentCultureIgnoreCase).ToList();
        for(int i=0;i<result.Count;i++)result[i].Number=(i+1).ToString("00");
        return result;
    }
}
public static class Import {
    public static string Validate(string text) {
        string value=text.Trim();
        if(value.Length>8192 || value.IndexOfAny(new[]{'"','\r','\n','\0'})>=0)throw new FormatException("Проверьте длину и формат ссылки.");
        if(value.StartsWith("magnet:?",StringComparison.OrdinalIgnoreCase)) {
            if(!Regex.IsMatch(value,@"^magnet:\?(?:[^&]*&)*xt=urn:btih:(?:[A-F0-9]{40}|[A-Z2-7]{32})(?:&|\z)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant) ||
                Regex.IsMatch(value,@"[\s\\\p{C}]"))throw new FormatException("Нужна magnet-ссылка BitTorrent v1 с btih.");
            return value;
        }
        var f=new FileInfo(Library.Local(value));
        if(!f.Exists||!f.Extension.Equals(".torrent",StringComparison.OrdinalIgnoreCase)||f.Length<8||f.Length>10485760||
           (f.Attributes & FileAttributes.ReparsePoint)!=0)throw new FormatException("Выберите локальный .torrent до 10 МБ.");
        using(var stream=f.OpenRead()){
            if(stream.ReadByte()!='d')throw new FormatException("Нет словаря .torrent.");
            stream.Position=stream.Length-1;
            if(stream.ReadByte()!='e')throw new FormatException("Файл .torrent неполный.");
        }
        return f.FullName;
    }
    public static ProcessStartInfo Request(string input,string binary) {
        var value=Validate(input);
        return new ProcessStartInfo {FileName=Library.Local(binary),Arguments="--add-stopped=true --skip-dialog=false \""+value+"\"",UseShellExecute=false};
    }
    public static string Client(){
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"qBittorrent","qbittorrent.exe");
    }
}
}
