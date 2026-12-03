using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using VirtualDesktop.Unlock;
using VirtualDesktop.LibraryOverrides;

class ScreenshotTests
{
    static int checks;
    static void Check(bool condition,string name) {if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
    static string FileName(DateTime time,string extension=".jpg") {return "VirtualDesktop.Android-"+time.ToString("yyyyMMdd-HHmmss",System.Globalization.CultureInfo.InvariantCulture)+extension;}
    static int Main(string[] args)
    {
        try
        {
            string directory=Path.GetFullPath(args[1]);Directory.CreateDirectory(directory);
            var preferences=new ScreenshotPreferences(Path.Combine(directory,"enabled"));
            Check(preferences.Enabled,"Game screenshot names are enabled by default");
            preferences.SetEnabled(false);
            Check(!new ScreenshotPreferences(Path.Combine(directory,"enabled")).Enabled,"Explicit screenshot opt-out persists across reloads");
            DateTime now=DateTime.UtcNow,then=now.AddHours(-2);string history=Path.Combine(directory,"sessions.xml");
            var naming=new ScreenshotNaming(history);
            naming.Record("forefront","Forefront",then.AddMinutes(-5),then.AddMinutes(5));
            naming.Record("gothic","Gothic 3",now.AddMinutes(-5),now);
            string original=Path.Combine(directory,FileName(then));
            Check(Path.GetFileName(naming.NamedPath(original,now,TimeZoneInfo.Utc))=="forefront-"+FileName(then).Substring("VirtualDesktop.Android-".Length),"Capture time names a delayed Forefront screenshot while another game is active");
            Check(new ScreenshotNaming(history).NamedPath(original,now,TimeZoneInfo.Utc)==naming.NamedPath(original,now,TimeZoneInfo.Utc),"Screenshot session history survives helper restart");
            Check(naming.NamedPath(Path.Combine(directory,FileName(now.AddDays(-2))),now,TimeZoneInfo.Utc)==null,"Unknown capture time keeps original filename");
            naming.Record("overlap","Another game",then.AddMinutes(-1),then.AddMinutes(1));
            Check(naming.NamedPath(original,now,TimeZoneInfo.Utc)==null,"Ambiguous game sessions are not guessed");naming.Remove("overlap");
            Check(naming.NamedPath(Path.Combine(directory,"cover.jpg"),now,TimeZoneInfo.Utc)==null&&naming.NamedPath(Path.Combine(directory,"VirtualDesktop.Android-invalid.jpg"),now,TimeZoneInfo.Utc)==null,"Non-screenshots and malformed timestamps remain untouched");
            Check(ScreenshotNaming.GamePrefix("  Foo: / Bar?  ")=="foo-bar"&&ScreenshotNaming.GamePrefix("CON.txt").StartsWith("game-")&&ScreenshotNaming.GamePrefix(".. / :")==null,"Unsafe game titles become safe lowercase filename prefixes");
            var bytes=new byte[]{1,2,3,4,5};string named=naming.NamedPath(original,now,TimeZoneInfo.Utc);
            string saved=ScreenshotNaming.SaveNew(named,bytes),duplicate=ScreenshotNaming.SaveNew(named,new byte[]{9});
            Check(File.ReadAllBytes(saved).SequenceEqual(bytes)&&duplicate!=saved&&File.ReadAllBytes(duplicate).SequenceEqual(new byte[]{9}),"Duplicate screenshots get unique names without overwriting image bytes");
            preferences.SetEnabled(true);Check(new ScreenshotPreferences(Path.Combine(directory,"enabled")).Enabled,"Screenshot preference persists when enabled");
            var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            var runtime=typeof(LaunchPresetRuntime).Assembly.GetType("VirtualDesktop.LibraryOverrides.ScreenshotRuntime",true);
            var flags=BindingFlags.Static|BindingFlags.NonPublic;
            var find=runtime.GetMethod("FindWriter",flags);var field=(FieldInfo)find.Invoke(null,new object[]{assembly});
            var stock=(Delegate)field.GetValue(null);
            Check(stock.Method.DeclaringType==typeof(File)&&stock.Method.Name=="WriteAllBytes","Real Streamer screenshot receiver resolves to the verified file writer");
            runtime.GetMethod("Install",flags).Invoke(null,new object[]{assembly,new Action<string>(Console.WriteLine),preferences,Path.Combine(directory,"hook-sessions.xml")});
            var callback=(Delegate)field.GetValue(null);
            Check(!Object.ReferenceEquals(stock,callback),"Streamer screenshot writer callback is replaced successfully");
            var local=DateTime.Now.AddMinutes(-1);
            var runningNaming=(ScreenshotNaming)runtime.GetField("naming",flags).GetValue(null);
            runningNaming.Record("hook-test","Forefront",local.ToUniversalTime().AddSeconds(-10),local.ToUniversalTime().AddSeconds(10));
            string input=Path.Combine(directory,FileName(local,".png"));callback.DynamicInvoke(input,bytes);
            string expected=Path.Combine(directory,"forefront-"+FileName(local,".png").Substring("VirtualDesktop.Android-".Length));
            Check(File.Exists(expected)&&!File.Exists(input)&&File.ReadAllBytes(expected).SequenceEqual(bytes),"Actual Streamer file callback saves the game prefix, timestamp, extension and original bytes");
            preferences.SetEnabled(false);callback.DynamicInvoke(input,new byte[]{8});
            Check(File.ReadAllBytes(input).SequenceEqual(new byte[]{8}),"Disabling the setting immediately restores original Streamer filenames");
            string unrelated=Path.Combine(directory,"unrelated.bin");callback.DynamicInvoke(unrelated,bytes);
            Check(File.ReadAllBytes(unrelated).SequenceEqual(bytes),"Other writes through the shared delegate preserve stock behavior");
            var begin=runtime.GetMethod("BeginLaunch",flags);
            Check(begin.Invoke(null,new object[]{1,(ulong)2981220})==null,"Disabled naming does not create game tracking sessions");
            field.SetValue(null,stock);
            Console.WriteLine("Screenshot checks passed: "+checks+". Owned files only; no live screenshot or Streamer changed.");return 0;
        }
        catch(Exception error) {Console.WriteLine(error);return 1;}
    }
}
