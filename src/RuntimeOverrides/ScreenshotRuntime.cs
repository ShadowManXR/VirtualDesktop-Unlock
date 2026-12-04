using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VirtualDesktop.Unlock;

namespace VirtualDesktop.LibraryOverrides
{
    internal static class ScreenshotRuntime
    {
        private static readonly object gate=new object();
        private static Action<string,byte[]> stock;
        private static Delegate replacement;
        private static Action<string> log;
        private static ScreenshotPreferences preferences;
        private static ScreenshotNaming naming;
        private static Timer timer;
        private static Session active;
        private static int polling;
        private static readonly object cropGate=new object();
        internal sealed class Session
        {
            internal readonly string Key=Guid.NewGuid().ToString("N"),Name,Target;
            internal readonly Stopwatch Age=Stopwatch.StartNew();
            internal DateTime? Start,LastSeen;
            internal DateTime Saved;
            internal Session(string name,string target) {Name=name;Target=target;}
        }
        internal static void Install(Assembly assembly,Action<string> logger,ScreenshotPreferences settings=null,string history=null)
        {
            if(replacement!=null)return;
            FieldInfo field=FindWriter(assembly);
            var original=field.GetValue(null) as Delegate;
            if(original==null||original.GetInvocationList().Length!=1||original.Method.DeclaringType!=typeof(File)||original.Method.Name!="WriteAllBytes"||original.Target!=null)
                throw new NotSupportedException("Screenshot writer target is not File.WriteAllBytes.");
            stock=(Action<string,byte[]>)Delegate.CreateDelegate(typeof(Action<string,byte[]>),original.Method);
            log=logger;preferences=settings??new ScreenshotPreferences(ScreenshotPreferences.DefaultPath);
            naming=new ScreenshotNaming(history??ScreenshotNaming.DefaultHistoryPath);
            var next=Delegate.CreateDelegate(field.FieldType,typeof(ScreenshotRuntime).GetMethod("Save",BindingFlags.Static|BindingFlags.NonPublic));
            field.SetValue(null,next);
            if(!Object.ReferenceEquals(field.GetValue(null),next))throw new IOException("Screenshot writer interception was not retained.");
            replacement=next;timer=new Timer(Poll,null,500,500);
            log("Screenshot naming hook installed at the verified screenshot file writer; enabled="+preferences.Enabled+".");
        }
        private static FieldInfo FindWriter(Assembly assembly)
        {
            var root=assembly.GetType("VirtualDesktop.Streamer.DynamicSettings",true).GetProperty("ScreenshotsRootPath");
            if(root==null||root.PropertyType!=typeof(string)||root.GetIndexParameters().Length!=0)throw new MissingMemberException("Screenshot folder property changed.");
            var getter=root.GetGetMethod(true);
            var connection=assembly.GetType("VirtualDesktop.Streamer.ConnectionManager",true);
            var candidates=new List<FieldInfo>();
            foreach(var type in connection.GetNestedTypes(BindingFlags.NonPublic|BindingFlags.Public))
            {
                var fields=type.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                if(!fields.Any(f=>f.FieldType==typeof(string))||!fields.Any(f=>f.FieldType==typeof(byte[])))continue;
                foreach(var method in type.GetMethods(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.DeclaredOnly))
                {
                    if(method.ReturnType!=typeof(void)||method.GetParameters().Length!=0)continue;
                    var references=References(method).ToArray();
                    if(!references.Any(m=>m is MethodInfo&&m.MetadataToken==getter.MetadataToken))continue;
                    foreach(var field in references.OfType<FieldInfo>().Distinct())
                    {
                        if(!field.IsStatic||!typeof(Delegate).IsAssignableFrom(field.FieldType))continue;
                        var invoke=field.FieldType.GetMethod("Invoke");var parameters=invoke.GetParameters();
                        if(invoke.ReturnType==typeof(void)&&parameters.Length==2&&parameters[0].ParameterType==typeof(string)&&parameters[1].ParameterType==typeof(byte[]))candidates.Add(field);
                    }
                }
            }
            var result=candidates.Distinct().ToArray();
            if(result.Length!=1)throw new NotSupportedException("Screenshot writer discovery was ambiguous: "+result.Length+" matches.");
            return result[0];
        }
        private static IEnumerable<MemberInfo> References(MethodInfo method)
        {
            var body=method.GetMethodBody();if(body==null)yield break;
            var code=body.GetILAsByteArray();
            var opcodes=typeof(OpCodes).GetFields(BindingFlags.Static|BindingFlags.Public).Select(f=>(OpCode)f.GetValue(null)).ToDictionary(o=>(ushort)o.Value);
            for(int index=0;index<code.Length;)
            {
                ushort value=code[index++];if(value==0xfe)value=(ushort)(0xfe00|code[index++]);
                var op=opcodes[value];int size;
                switch(op.OperandType)
                {
                    case OperandType.InlineNone:size=0;break;
                    case OperandType.ShortInlineBrTarget:case OperandType.ShortInlineI:case OperandType.ShortInlineVar:size=1;break;
                    case OperandType.InlineVar:size=2;break;
                    case OperandType.InlineI8:case OperandType.InlineR:size=8;break;
                    case OperandType.InlineSwitch:size=4+4*BitConverter.ToInt32(code,index);break;
                    case OperandType.InlineField:case OperandType.InlineMethod:
                        yield return method.Module.ResolveMember(BitConverter.ToInt32(code,index));size=4;break;
                    default:size=4;break;
                }
                index+=size;
            }
        }
        internal static Session BeginLaunch(int platform,ulong id)
        {
            if(replacement==null)return null;
            lock(gate)
            {
                Close();
                if(!preferences.Enabled)return null;
                try
                {
                    string name,target;
                    if(platform==1&&id>0&&id<=UInt32.MaxValue)
                    {
                        string directory=SteamGameLifetime.InstallDirectory((uint)id);
                        string manifest=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(directory)),"appmanifest_"+id+".acf");
                        var match=Regex.Match(File.ReadAllText(manifest),"\"name\"\\s+\"((?:\\\\.|[^\"\\\\])*)\"",RegexOptions.IgnoreCase);
                        if(!match.Success)return null;
                        name=match.Groups[1].Value.Replace("\\\"","\"").Replace("\\\\","\\");target=directory.TrimEnd('\\')+"\\";
                    }
                    else if(platform==0&&VentureRuntime.ScreenshotDescription(id,out name,out target)) { }
                    else return null;
                    if(ScreenshotNaming.GamePrefix(name)==null)return null;
                    active=new Session(name,Path.GetFullPath(target));return active;
                }
                catch(Exception error) { log("Screenshot game name unavailable: "+error.GetBaseException().Message);return null; }
            }
        }
        internal static async Task ObserveLaunch(Session session,Task launch)
        { try {await launch.ConfigureAwait(false);}catch {Cancel(session);throw;} }
        internal static void Cancel(Session session)
        {
            lock(gate)if(active==session) { naming.Remove(session.Key);active=null; }
        }
        private static void Close()
        {
            if(active==null)return;
            if(active.Start.HasValue&&active.LastSeen.HasValue)naming.Record(active.Key,active.Name,active.Start.Value,active.LastSeen.Value);
            active=null;
        }
        private static void Refresh()
        {
            lock(gate)
            {
                if(active==null)return;
                if(!preferences.Enabled) {Close();return;}
                var now=DateTime.UtcNow;
                if(SteamGameLifetime.RunningTargets(new[]{active.Target}).Count!=0)
                {
                    if(!active.Start.HasValue) {active.Start=now;log("Screenshot game session observed: "+active.Name);}
                    active.LastSeen=now;
                    if((now-active.Saved).TotalSeconds>=5) {naming.Record(active.Key,active.Name,active.Start.Value,now);active.Saved=now;}
                }
                else if(active.LastSeen.HasValue?(now-active.LastSeen.Value).TotalSeconds>=2:active.Age.Elapsed.TotalSeconds>=45)Close();
            }
        }
        private static void Poll(object unused)
        {
            if(Interlocked.Exchange(ref polling,1)!=0)return;
            try {Refresh();}catch(Exception error) {lock(gate)active=null;log("Screenshot session tracking failed: "+error.GetBaseException().Message);}
            finally {Volatile.Write(ref polling,0);}
        }
        private static void Save(string path,byte[] data)
        {
            string named=null;
            bool requested=false;
            bool screenshot=ScreenshotNaming.IsScreenshotPath(path);
            try
            {
                if(preferences.Enabled&&screenshot)
                {
                    requested=true;
                    Refresh();
                    lock(gate)if(active!=null&&active.Start.HasValue&&active.LastSeen.HasValue)naming.Record(active.Key,active.Name,active.Start.Value,active.LastSeen.Value);
                    named=naming.NamedPath(path,DateTime.UtcNow,TimeZoneInfo.Local);
                }
            }
            catch(Exception error) {log("Screenshot naming unavailable; using the original filename: "+error.GetBaseException().Message);}
            if(screenshot&&preferences.CropEnabled)
            {
                try
                {
                    byte[] cropped;System.Drawing.Rectangle region;System.Drawing.Size original;string reason;
                    bool changed;
                    lock(cropGate)changed=ScreenshotCropper.TryCrop(data,out cropped,out region,out original,out reason);
                    if(changed)
                    {
                        string backup;
                        string result=ScreenshotCropper.SaveWithOriginal(named??path,cropped,data,out backup);
                        log("Screenshot cropped: "+original.Width+"x"+original.Height+" -> "+region.Width+"x"+region.Height+"; x="+region.X+"; y="+region.Y+"; file="+Path.GetFileName(result)+"; original="+backup);
                        return;
                    }
                    log("Screenshot crop skipped: "+reason+".");
                }
                catch(Exception error) {log("Screenshot crop failed; keeping the uncropped image: "+error.GetBaseException().Message);}
            }
            if(named==null) {stock(path,data);if(requested)log("Screenshot kept its original filename: no unambiguous recorded game matched its capture time.");return;}
            string saved=ScreenshotNaming.SaveNew(named,data);
            log("Screenshot saved with game name: "+Path.GetFileName(saved));
        }
    }
}
