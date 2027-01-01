using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Threading;

[assembly:AssemblyTitle("Hidizs Drop")]
[assembly:AssemblyProduct("Hidizs Drop Public")]
[assembly:AssemblyVersion("0.8.0.0")]
[assembly:AssemblyFileVersion("0.8.0.0")]
namespace Drop {
public sealed class Shell {
    public readonly Window Window;
    readonly string profile;
    readonly Action<string> handoff;
    readonly ListBox list;
    readonly Slider seek;
    readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};
    List<Song> all=new List<Song>();
    List<Song> view=new List<Song>();
    List<Song> queue=new List<Song>();
    string folder;
    Song current;
    MediaPlayer player;
    bool paused, updating;
    CancellationTokenSource active;
    public T Get<T>(string name) where T:class {return (T)Window.FindName(name);}
    TextBlock Label(string name){return Get<TextBlock>(name);}
    TextBox Field(string name){return Get<TextBox>(name);}
    Button Btn(string name){return Get<Button>(name);}
    [STAThread] public static void Main(){
        var app=new Application();
        var shell=new Shell(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HidizsDrop.Public"),Launch);
        app.Run(shell.Window);
    }
    static void Launch(string input){
        var info=Import.Request(input,Import.Client());
        if(!File.Exists(info.FileName))throw new IOException("Нужен qBittorrent x64 версии 5.1.4 или новее в Program Files. См. README.");
        Version version;
        if(!Version.TryParse((FileVersionInfo.GetVersionInfo(info.FileName).ProductVersion??"").TrimStart('v','V'),out version)||version<new Version(5,1,4))
            throw new IOException("Проверьте версию qBittorrent. Нужна стабильная версия от 5.1.4.");
        using(Process.Start(info)){}
    }
    public Shell(string directory,Action<string> onImport){
        profile=Path.Combine(directory,"folder.txt");handoff=onImport;
        using(var stream=typeof(Shell).Assembly.GetManifestResourceStream("Window.xaml"))
            Window=(Window)XamlReader.Load(stream);
        list=Get<ListBox>("Songs");seek=Get<Slider>("Seek");
        Window.Loaded+=async delegate {
            try {if(File.Exists(profile))await Load(File.ReadAllText(profile));}
            catch(Exception e){Label("Count").Text=e.Message;}
        };
        Window.Closed+=delegate {if(active!=null)active.Cancel();Reset();};
        Btn("Choose").Click+=Choose;
        Btn("ChooseEmpty").Click+=Choose;
        Btn("Refresh").Click+=async delegate {await Load(folder);};
        Field("Query").TextChanged+=delegate {Filter();};
        list.SelectionChanged+=delegate {UpdateSend();};
        list.MouseDoubleClick+=(s,e)=>{
            var item=ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject) as ListBoxItem;
            if(item!=null)Start(item.Content as Song);
        };
        list.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){Start(list.SelectedItem as Song);e.Handled=true;}};
        Btn("Play").Click+=delegate {
            var selected=list.SelectedItem as Song;
            if(player==null||selected!=null&&selected!=current){Start(selected??view.FirstOrDefault());return;}
            if(paused)player.Play();else player.Pause();
            paused=!paused;PlayingState();
        };
        Btn("Stop").Click+=delegate {Reset();};
        Btn("Prev").Click+=delegate {Step(-1);};
        Btn("Next").Click+=delegate {Step(1);};
        Get<Slider>("Volume").ValueChanged+=delegate {if(player!=null)player.Volume=Get<Slider>("Volume").Value;};
        seek.ValueChanged+=delegate {if(!updating&&player!=null&&seek.IsEnabled)player.Position=TimeSpan.FromSeconds(seek.Value);};
        timer.Tick+=delegate {
            if(player==null||!seek.IsEnabled)return;
            updating=true;
            if(!seek.IsMouseCaptureWithin)seek.Value=player.Position.TotalSeconds;
            Label("Elapsed").Text=Time(player.Position);
            updating=false;
        };
        Btn("Connect").Click+=async delegate {await Transfer(false);};
        Btn("Send").Click+=async delegate {await Transfer(true);};
        Btn("Cancel").Click+=delegate {if(active!=null)active.Cancel();};
        Btn("ImportOpen").Click+=delegate {Overlay(true);};
        Btn("Back").Click+=delegate {Overlay(false);};
        Window.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape&&Get<Grid>("Overlay").IsVisible)Overlay(false);};
        Btn("Pick").Click+=delegate {
            var dialog=new Microsoft.Win32.OpenFileDialog{Filter="BitTorrent (*.torrent)|*.torrent",CheckFileExists=true};
            if(dialog.ShowDialog(Window)==true)Field("Input").Text=dialog.FileName;
        };
        Field("Input").TextChanged+=delegate {Get<CheckBox>("Consent").IsChecked=false;Label("ImportError").Text="";};
        Get<CheckBox>("Consent").Checked+=delegate {Btn("Launch").IsEnabled=true;};
        Get<CheckBox>("Consent").Unchecked+=delegate {Btn("Launch").IsEnabled=false;};
        Btn("Launch").Click+=delegate {
            if(Get<CheckBox>("Consent").IsChecked!=true)return;
            try {
                handoff(Import.Validate(Field("Input").Text));Overlay(false);
                Label("Count").Text="Запрос отправлен. Проверьте файлы и папку в qBittorrent. После загрузки обновите библиотеку.";
            }catch(Exception e){Label("ImportError").Text=e.Message;}
        };
    }
    void Overlay(bool show){
        Get<CheckBox>("Consent").IsChecked=false;Field("Input").Clear();Label("ImportError").Text="";
        Get<Grid>("Overlay").Visibility=show?Visibility.Visible:Visibility.Collapsed;
        if(show)Field("Input").Focus();else Btn("ImportOpen").Focus();
    }
    async void Choose(object sender,RoutedEventArgs args){
        using(var dialog=new System.Windows.Forms.FolderBrowserDialog{Description="Выберите папку с музыкой",ShowNewFolderButton=false}){
            if(dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK)await Load(dialog.SelectedPath);
        }
    }
    int skipped;
    public async Task Load(string path){
        Btn("Choose").IsEnabled=Btn("ChooseEmpty").IsEnabled=Btn("Refresh").IsEnabled=false;
        Label("Count").Text="Читаем папки…";
        try {
            int ignored=0;
            var songs=await Task.Run(()=>Library.Scan(path,out ignored));
            Reset();folder=path;all=songs;skipped=ignored;
            Label("Location").Text=folder;Label("Location").ToolTip=folder;
            Field("Query").Clear();Filter();
            Directory.CreateDirectory(Path.GetDirectoryName(profile));
            File.WriteAllText(profile,folder);
        }catch(Exception e){Label("Count").Text=e.Message;}
        finally {Btn("Choose").IsEnabled=Btn("ChooseEmpty").IsEnabled=true;Btn("Refresh").IsEnabled=folder!=null;}
    }
    void Filter(){
        string q=Field("Query").Text.Trim();
        Label("Hint").Visibility=Field("Query").Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        view=all.Where(t=>(t.Title+" "+t.Album+" "+t.Type).IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();
        list.ItemsSource=view;
        Get<StackPanel>("Empty").Visibility=view.Count==0?Visibility.Visible:Visibility.Collapsed;
        Label("EmptyTitle").Text=q!=""?"Ничего не найдено":folder==null?"Добавьте музыку":"Аудиофайлов нет";
        Label("EmptyNote").Text=q!=""?"Измените запрос или очистите поиск":"Выберите папку с треками на компьютере";
        Label("Count").Text="Треков "+view.Count+" из "+all.Count+(skipped>0?"  ·  Пропущено папок "+skipped:"")+"  ·  Двойной щелчок для прослушивания";
    }
    static string Time(TimeSpan value){return ((int)value.TotalMinutes)+":"+value.Seconds.ToString("00");}
    void Reset(){
        timer.Stop();var old=player;player=null;if(old!=null)old.Close();
        current=null;paused=false;seek.IsEnabled=false;seek.Value=0;
        Label("Now").Text="Выберите трек";Label("State").Text="Прослушивание на компьютере";
        Label("Duration").Text=Label("Elapsed").Text="0:00";Btn("Play").Content="\uE768";
    }
    void PlayingState(){
        Label("State").Text=paused?"Пауза":current.Album;
        Btn("Play").Content=paused?"\uE768":"\uE769";
    }
    void Step(int delta){
        if(current==null){Start(list.SelectedItem as Song??view.FirstOrDefault());return;}
        int index=queue.IndexOf(current)+delta;
        if(index>=queue.Count){Reset();return;}
        Start(queue[Math.Max(index,0)],false);
    }
    void Failed(){Reset();Label("State").Text="Проверьте файл и поддержку кодека в Windows.";}
    void Start(Song song,bool capture=true){
        if(song==null)return;
        if(capture)queue=view;
        Reset();current=song;
        if(view.Contains(song)){list.SelectedItem=song;list.ScrollIntoView(song);}
        Label("Now").Text=song.Title;Label("State").Text="Открываем файл…";
        var media=new MediaPlayer();player=media;
        media.Volume=Get<Slider>("Volume").Value;
        media.MediaOpened+=delegate {
            if(player!=media)return;
            if(media.NaturalDuration.HasTimeSpan){
                seek.Maximum=media.NaturalDuration.TimeSpan.TotalSeconds;
                Label("Duration").Text=Time(media.NaturalDuration.TimeSpan);seek.IsEnabled=true;
            }
            PlayingState();timer.Start();
        };
        media.MediaFailed+=delegate {if(player==media)Failed();};
        media.MediaEnded+=delegate {if(player==media)Step(1);};
        try {media.Open(new Uri(song.PathName));media.Play();Btn("Play").Content="\uE769";}catch(Exception){Failed();}
    }
    void UpdateSend(){Btn("Send").IsEnabled=active==null&&list.SelectedItems.Count>0;}
    async Task Transfer(bool send){
        if(active!=null)return;
        var items=list.SelectedItems.Cast<Song>().ToArray();
        var token=new CancellationTokenSource();active=token;
        var bar=Get<ProgressBar>("Progress");bar.Value=0;
        var status=Label("Status");status.Text="Проверяем подключение…";
        Field("Address").IsEnabled=Field("Folder").IsEnabled=Btn("Connect").IsEnabled=false;
        Btn("Cancel").Visibility=Visibility.Visible;UpdateSend();
        int done=0;
        try {
            var card=new Card(Field("Address").Text,Field("Folder").Text,token.Token);
            int count=await Task.Run(()=>card.Connect());
            Field("Folder").Text=card.Folder;
            status.Text="Подключено. Записей в папке "+count+".";
            if(!send)return;
            foreach(var song in items){
                string result=await Task.Run(()=>card.Send(song.PathName,(p,text)=>Window.Dispatcher.Invoke(new Action(()=>{
                    bar.Value=100*(done+p)/items.Length;
                    status.Text=text+" · "+(done+1)+" из "+items.Length+"\n"+song.Title;
                }))));
                done++;bar.Value=100.0*done/items.Length;
                status.Text=items.Length==1?result:"Проверено "+done+" из "+items.Length;
            }
        }catch(Exception e){
            status.Text=(token.IsCancellationRequested?"Прервано.":e.Message)+(send?" Проверено "+done+" из "+items.Length+". Оригиналы сохранены.":"");
        }finally{
            active=null;token.Dispose();Btn("Cancel").Visibility=Visibility.Collapsed;
            Field("Address").IsEnabled=Field("Folder").IsEnabled=Btn("Connect").IsEnabled=true;UpdateSend();
        }
    }
}
}
