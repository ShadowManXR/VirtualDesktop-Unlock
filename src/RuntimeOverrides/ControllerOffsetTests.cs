using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using VirtualDesktop.Unlock;
using VirtualDesktop.LibraryOverrides;

class ControllerOffsetTests
{
    static int checks;
    static void Check(bool condition,string name) { if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS "+name); }
    static bool Near(float a,float b) { return Math.Abs(a-b)<.0001f; }
    static void PoseMath()
    {
        float qx=0,qy=0,qz=0,qw=1,px=1,py=2,pz=3,vx=0,vy=0,vz=0,ax=0,ay=0,az=0;
        var offset=new ControllerPoseOffset(.1f,0,0,0,90,0);
        Check(offset.Apply(ref qx,ref qy,ref qz,ref qw,ref px,ref py,ref pz,ref vx,ref vy,ref vz,ref ax,ref ay,ref az,0,2,0),"Valid rigid controller correction accepted");
        Check(Near(px,1.1f)&&py==2&&pz==3&&Near(qy,(float)Math.Sqrt(.5)),"Controller-local translation and rotation compose raw pose");
        Check(Near(vz,-.2f)&&Near(ax,-.4f),"Offset origin receives tangential velocity and centripetal acceleration");
        qx=0;qy=(float)Math.Sqrt(.5);qz=0;qw=qy;px=py=pz=vx=vy=vz=ax=ay=az=0;
        offset.Apply(ref qx,ref qy,ref qz,ref qw,ref px,ref py,ref pz,ref vx,ref vy,ref vz,ref ax,ref ay,ref az,0,0,0);
        Check(Near(px,0)&&Near(pz,-.1f)&&Near(Math.Abs(qy),1),"Translation follows controller orientation rather than world axes");
        qw=Single.NaN;px=2;
        Check(!offset.Apply(ref qx,ref qy,ref qz,ref qw,ref px,ref py,ref pz,ref vx,ref vy,ref vz,ref ax,ref ay,ref az,0,0,0)&&px==2,"Invalid tracking pose is forwarded without partial writes");
        qx=qy=qz=0;qw=.99f;px=1;py=2;pz=3;
        new ControllerPoseOffset(0,0,0,0,0,0).Apply(ref qx,ref qy,ref qz,ref qw,ref px,ref py,ref pz,ref vx,ref vy,ref vz,ref ax,ref ay,ref az,0,0,0);
        Check(qw==.99f&&px==1&&py==2&&pz==3,"Zero offset preserves raw pose exactly, including quaternion quantization");
    }
    static void WriteFloat(byte[] data,int offset,float value) { Array.Copy(BitConverter.GetBytes(value),0,data,offset,4); }
    static float Float(byte[] data,int offset) { return BitConverter.ToSingle(data,offset); }
    static void Publisher(string streamer)
    {
        var assembly=Assembly.LoadFrom(Path.GetFullPath(streamer));var module=assembly.ManifestModule;
        var inputField=StreamerProfile.Field(module,0x04014B61);
        var original=StreamerProfile.Method(module,0x06000410);
        var body=original.GetMethodBody().GetILAsByteArray();
        Check(body[0x43]==0x7d,"Verified original tracking publication instruction");
        var output=module.ResolveField(BitConverter.ToInt32(body,0x44));
        Check(output.FieldType==inputField.FieldType,"Resolved network frame and DriverData publication agree");
        var runtime=typeof(LaunchPresetRuntime).Assembly.GetType("VirtualDesktop.LibraryOverrides.ControllerOffsetRuntime",true);
        var publisher=(DynamicMethod)runtime.GetMethod("CreatePublisher",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{output});
        var bridge=new DynamicMethod("TestPublishController",typeof(void),new[]{typeof(IntPtr),typeof(IntPtr)},typeof(ControllerOffsetTests),true);
        var il=bridge.GetILGenerator();il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Conv_U);il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Conv_U);il.Emit(OpCodes.Ldobj,output.FieldType);il.Emit(OpCodes.Call,publisher);il.Emit(OpCodes.Ret);
        var publish=(Action<IntPtr,IntPtr>)bridge.CreateDelegate(typeof(Action<IntPtr,IntPtr>));
        var active=runtime.GetField("active",BindingFlags.Static|BindingFlags.NonPublic);
        int offset=(int)runtime.GetMethod("Offset",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{output}),length=Marshal.SizeOf(output.FieldType);
        IntPtr input=Marshal.AllocHGlobal(length),destination=Marshal.AllocHGlobal(1024);
        try
        {
            var raw=new byte[length];for(int i=0;i<56;i++)raw[i]=0x5a;
            WriteFloat(raw,56+12,1);WriteFloat(raw,124+12,1);raw[56+64]=raw[124+64]=1;
            raw[56+65]=23;raw[124+65]=24;
            Marshal.Copy(raw,0,input,length);var sentinels=Enumerable.Repeat((byte)0xa5,1024).ToArray();Marshal.Copy(sentinels,0,destination,1024);
            publish(destination,input);var data=new byte[length];Marshal.Copy(IntPtr.Add(destination,offset),data,0,length);
            Check(raw.SequenceEqual(data),"Disabled Streamer hook publishes exact original tracking bytes");
            var profile=new ControllerOffsetProfile(true,Path.GetFullPath(streamer),new ControllerPoseOffset(.05f,0,0,0,0,0),new ControllerPoseOffset(0,-.03f,0,0,0,90));active.SetValue(null,profile);
            publish(destination,input);Marshal.Copy(IntPtr.Add(destination,offset),data,0,length);
            Check(Near(Float(data,72),.05f)&&Near(Float(data,144),-.03f),"Real Streamer schema receives independent left/right corrections");
            Check(data.Take(56).SequenceEqual(raw.Take(56))&&data[120]==1&&data[121]==23&&data[188]==1&&data[189]==24,"Head pose, tracking flags and controller metadata remain intact");
            var originalInput=new byte[length];Marshal.Copy(input,originalInput,0,length);
            Check(originalInput.SequenceEqual(raw),"Publisher modifies a by-value copy without accumulating offsets in network input");
            var memory=new byte[1024];Marshal.Copy(destination,memory,0,1024);
            Check(memory.Take(offset).All(b=>b==0xa5)&&memory.Skip(offset+length).All(b=>b==0xa5),"Controller button state and adjacent DriverData are untouched");
            raw[120]=raw[188]=0;Marshal.Copy(raw,0,input,length);publish(destination,input);Marshal.Copy(IntPtr.Add(destination,offset),data,0,length);
            Check(raw.SequenceEqual(data),"Lost controller tracking is passed through unchanged");
            active.SetValue(null,null);raw[120]=raw[188]=1;Marshal.Copy(raw,0,input,length);publish(destination,input);Marshal.Copy(IntPtr.Add(destination,offset),data,0,length);
            Check(raw.SequenceEqual(data),"Clearing the active game restores original controller poses");
            var remapper=runtime.Assembly.GetType("VirtualDesktop.LibraryOverrides.ButtonRemapRuntime",true);
            remapper.GetMethod("Install",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{assembly,new Func<bool>(()=>false),new Action<string>(Console.WriteLine)});
            Check(remapper.GetField("trackingPublisher",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null)!=null,
                "Verified real Streamer publisher detour contains both tracking and button hooks");
            var setMapping=new DynamicMethod("SetControllerTestMapping",typeof(void),new[]{typeof(object),typeof(IntPtr)},typeof(ControllerOffsetTests),true);
            var mappingIl=setMapping.GetILGenerator();mappingIl.Emit(OpCodes.Ldarg_0);mappingIl.Emit(OpCodes.Castclass,original.DeclaringType);
            mappingIl.Emit(OpCodes.Ldarg_1);mappingIl.Emit(OpCodes.Conv_U);mappingIl.Emit(OpCodes.Stfld,StreamerProfile.Field(module,0x0400029A));mappingIl.Emit(OpCodes.Ret);
            var setPointer=(Action<object,IntPtr>)setMapping.CreateDelegate(typeof(Action<object,IntPtr>));
            object targetObject=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(original.DeclaringType);
            object networkFrame=Activator.CreateInstance(original.GetParameters()[0].ParameterType.GetElementType());
            inputField.SetValue(networkFrame,Marshal.PtrToStructure(input,output.FieldType));setPointer(targetObject,destination);
            active.SetValue(null,profile);original.Invoke(targetObject,new[]{networkFrame});
            Marshal.Copy(IntPtr.Add(destination,offset),data,0,length);
            Check(Near(Float(data,72),.05f)&&Near(Float(data,144),-.03f),"Actual redirected Streamer writer publishes corrected controller poses into owned DriverData");
            active.SetValue(null,null);
            string directory=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"controller-profiles-test");Directory.CreateDirectory(directory);
            Environment.SetEnvironmentVariable("VD_CONTROLLER_OFFSETS_DIRECTORY",directory);
            string target=Path.Combine(directory,"NotRunning.exe"),profilePath=ControllerOffsetProfile.ProfilePath(directory,"2345678901");
            using(var file=new BinaryWriter(File.Create(profilePath),Encoding.Unicode))
            {
                file.Write(ControllerOffsetProfile.Magic);file.Write(1u);file.Write((uint)target.Length);file.Write(Encoding.Unicode.GetBytes(target));
                for(int i=0;i<12;i++)file.Write(i==0?.05f:0f);
            }
            var begin=runtime.GetMethod("BeginLaunch",BindingFlags.Static|BindingFlags.NonPublic);
            var started=begin.Invoke(null,new object[]{1,(ulong)2345678901});
            Check(started!=null&&active.GetValue(null)!=null,"Per-game Streamer offsets arm before launch without checking OpenXR runtime");
            var observe=runtime.GetMethod("ObserveLaunch",BindingFlags.Static|BindingFlags.NonPublic);
            var failed=new TaskCompletionSource<bool>();failed.SetException(new InvalidOperationException("Test launch failure"));
            var observed=(Task)observe.Invoke(null,new object[]{started,failed.Task});try{observed.GetAwaiter().GetResult();}catch(InvalidOperationException){}
            Check(observed.IsFaulted&&active.GetValue(null)==null,"Failed game launch clears Streamer controller adjustments");
            started=begin.Invoke(null,new object[]{1,(ulong)2345678901});
            started.GetType().GetField("Seen",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(started,TimeSpan.FromSeconds(-3));
            runtime.GetMethod("Poll",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{null});
            System.Threading.SpinWait.SpinUntil(()=>active.GetValue(null)==null,2000);
            Check(active.GetValue(null)==null,"Game exit lifetime check restores unmodified tracking");
            Check(begin.Invoke(null,new object[]{1,(ulong)2345678902})==null&&active.GetValue(null)==null,"Unconfigured game keeps controller adjustment disabled");
            Check(SteamGameLifetime.RunningTargets(new[]{ProcessPath()}).Count==1&&SteamGameLifetime.RunningTargets(new[]{target}).Count==0,
                "Custom-game lifetime matches the exact executable");
            Environment.SetEnvironmentVariable("VD_CONTROLLER_OFFSETS_DIRECTORY",null);
        }
        finally { active.SetValue(null,null);Marshal.FreeHGlobal(input);Marshal.FreeHGlobal(destination); }
    }
    static string ProcessPath() { using(var process=System.Diagnostics.Process.GetCurrentProcess())return process.MainModule.FileName; }
    static int Main(string[] args)
    {
        try { PoseMath();Publisher(args[0]);Console.WriteLine("Controller offset checks passed: "+checks+". Owned buffers only; no running Streamer or game accessed.");return 0; }
        catch(Exception error) {Console.WriteLine(error);return 1;}
    }
}
