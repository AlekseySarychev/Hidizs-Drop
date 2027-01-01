using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Drop;

class Smoke {
    static Shell ui;
    static Button Button(string name){return ui.Get<Button>(name);}
    static TextBox Field(string name){return ui.Get<TextBox>(name);}
    static string Label(string name){return ui.Get<TextBlock>(name).Text;}
    static void Check(bool ok,string test){
        if(!ok)throw new Exception(test+" "+Label("State")+" "+Label("Status"));
        Console.WriteLine("OK "+test);
    }
    static void Click(string name){
        var b=Button(name);
        if(!b.IsEnabled)throw new Exception(name);
        b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    }
    static async Task Wait(Func<bool> ready){
        for(int i=0;i<150&&!ready();i++)await Task.Delay(50);
    }
    static string sent;
    static void ImportFile(string value){
        Click("ImportOpen");
        Field("Input").Text=value;
        Check(!Button("Launch").IsEnabled,"consent");
        ui.Get<CheckBox>("Consent").IsChecked=true;
        Click("Launch");
    }
    static async Task Run(string[] args){
        await ui.Load(args[0]);
        var list=ui.Get<ListBox>("Songs");
        Check(list.Items.Count==2&&((Song)list.Items[0]).Title=="2","library");
        Field("Query").Text="10";
        Check(list.Items.Count==1,"search");
        Field("Query").Clear();
        list.SelectedIndex=0;
        Click("Play");
        await Wait(()=>Label("Elapsed")!="0:00");
        Check(Label("Elapsed")!="0:00","WAV playback");
        Click("Play");
        Check(Label("State")=="Пауза","pause");
        Click("Play");
        await Wait(()=>Label("Now")=="10");
        Check(Label("Now")=="10","auto next");
        Click("Stop");
        Check(Label("Elapsed")=="0:00","stop");
        ImportFile("invalid");
        Check(sent==null&&Label("ImportError").Length>0,"invalid input");
        Click("Back");
        var magnet="magnet:?xt=urn:btih:"+new string('0',40);
        ImportFile(magnet);
        Check(sent==magnet,"magnet");
        ImportFile(Path.Combine(args[0],"test file.torrent"));
        Check(sent.EndsWith("test file.torrent"),"local torrent");
        Field("Address").Text=args[1];
        Click("Connect");
        await Wait(()=>Button("Connect").IsEnabled);
        Check(Label("Status").StartsWith("Подключено"),"connection");
        list.SelectedIndex=0;
        foreach(var outcome in new[]{"Проверено","Уже на плеере","Проверено","Проверка копии"}){
            if(outcome=="Проверка копии")list.SelectedIndex=1;
            Click("Send");
            await Wait(()=>Button("Connect").IsEnabled);
            Check(Label("Status").StartsWith(outcome),outcome);
        }
        Check(File.Exists(((Song)list.Items[0]).PathName),"original kept");
    }
    [STAThread] static int Main(string[] args){
        var app=new Application();
        ui=new Shell(Path.Combine(args[0],"profile"),value=>{
            var request=Import.Request(value,typeof(Smoke).Assembly.Location);
            if(request.UseShellExecute||request.Arguments!="--add-stopped=true --skip-dialog=false \""+value+"\"")
                throw new Exception("client arguments");
            sent=value;
        });
        ui.Window.ContentRendered+=async delegate {
            try {await Run(args);}
            catch(Exception e){Console.Error.WriteLine(e.Message);Environment.ExitCode=1;}
            finally {ui.Window.Close();}
        };
        app.Run(ui.Window);
        return Environment.ExitCode;
    }
}

