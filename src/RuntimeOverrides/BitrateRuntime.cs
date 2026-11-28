using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Threading;
using System.Xml;
using System.Globalization;
using VirtualDesktop.Unlock;

namespace VirtualDesktop.LibraryOverrides
{
    public static class BitrateRuntime
    {
        private static volatile BitrateConfiguration current = new BitrateConfiguration();
        private static readonly Dictionary<long, int> stock = new Dictionary<long, int>();
        private static readonly Dictionary<int,int> desktopStock=new Dictionary<int,int>();
        private static Assembly streamer;
        private static Action<string> log;
        private static DispatcherTimer timer;
        private static string revision;
        private static string failedRevision;
        private static bool installed;
        private static FieldInfo activeCodecField;
        private static FieldInfo sharedSettingsField;
        private static string lastDiagnostics;
        private static DateTime nextDiagnostics;
        private static Func<object,IntPtr> nativeConfiguration;
        private static Type nativeWrapperType;
        private static bool updatedStreamer;
        private static int nativeAverageOffset;
        private static int nativeMaximumOffset;
        private static string ConfigurationPath { get { return Environment.GetEnvironmentVariable("VD_BITRATE_CONFIG") ?? BitrateConfiguration.DefaultPath; } }
        private static string StatusPath { get { return Environment.GetEnvironmentVariable("VD_BITRATE_STATUS") ?? Path.Combine(Path.GetDirectoryName(ConfigurationPath), "BitrateStatus.xml"); } }

        public static void Install(Assembly assembly, Action<string> logger)
        {
            if (installed) return;
            Version version=assembly.GetName().Version;
            StreamerProfile.Verify(assembly);
            updatedStreamer=StreamerProfile.IsModern(assembly);
            if(IntPtr.Size!=8) throw new NotSupportedException("Bitrate overrides require x64.");
            streamer = assembly; log = logger;
            InitializeNativeDiagnostics();
            var sharedType=assembly.GetType("VirtualDesktop.Mobile.SharedStreamerSettings",true);
            activeCodecField=sharedType.GetField("_activeCodec",BindingFlags.Instance|BindingFlags.NonPublic);
            for(var baseType=sharedType;baseType!=null;baseType=baseType.BaseType)
            {
                sharedSettingsField=baseType.GetField("<Default>k__BackingField",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
                if(sharedSettingsField!=null)break;
            }
            var method = StreamerProfile.Method(assembly.ManifestModule, updatedStreamer?0x060212CD:0x060212B6) as MethodInfo;
            var parameters = method.GetParameters();
            if (!method.IsStatic || method.ReturnType != typeof(int) || parameters.Length != 3 || parameters[0].ParameterType.FullName != "Xenko.VR.HmdType" || parameters[1].ParameterType.FullName != "VirtualDesktop.Net.VideoCodec" || parameters[2].ParameterType != typeof(bool))
                throw new MissingMethodException("Unexpected bitrate calculation signature.");
            foreach (object headset in Enum.GetValues(parameters[0].ParameterType))
                foreach (object codec in Enum.GetValues(parameters[1].ParameterType))
                    foreach (bool foveated in new[] { false, true })
                        stock[Key(Convert.ToInt32(headset),Convert.ToInt32(codec),foveated)] = (int)method.Invoke(null,new[] { headset,codec,(object)foveated });
            // Install once, before client streaming starts. Runtime toggles only swap an immutable
            // configuration reference; they never rewrite running machine code again.
            var replacement = typeof(BitrateRuntime).GetMethod("Dispatch", BindingFlags.Static | BindingFlags.NonPublic);
            InstallRedirect(method,replacement,new byte[]{0x55,0x57,0x56,0x53,0x48,0x83,0xec,0x28,0x48,0x8d,0x6c,0x24,0x40});
            if(updatedStreamer)
            {
                var desktop=(MethodInfo)StreamerProfile.Method(assembly.ManifestModule,0x060212CA);
                if(!desktop.IsStatic || desktop.ReturnType!=typeof(int) || desktop.GetParameters().Length!=1 || desktop.GetParameters()[0].ParameterType.FullName!="Xenko.VR.HmdType")throw new MissingMethodException("Unexpected desktop bitrate ceiling signature.");
                foreach(object headset in Enum.GetValues(desktop.GetParameters()[0].ParameterType))desktopStock[Convert.ToInt32(headset)]=(int)desktop.Invoke(null,new[]{headset});
                InstallRedirect(desktop,typeof(BitrateRuntime).GetMethod("DesktopDispatch",BindingFlags.Static|BindingFlags.NonPublic),new byte[]{0x55,0x56,0x48,0x83,0xec,0x38,0x48,0x8d,0x6c,0x24,0x40,0x48,0x89,0x65,0xe0});
                log("Desktop monitor bitrate hook installed; limits are shared across monitors.");
            }
            installed = true;
            log("Bitrate hook installed; stock fallback captured; profile updates are atomic.");
            RefreshNow(false);
            if (System.Windows.Application.Current != null)
            {
                timer = new DispatcherTimer(DispatcherPriority.Normal);
                timer.Interval = TimeSpan.FromSeconds(1);
                timer.Tick += delegate { RefreshNow(true); ReportDiagnostics(); };
                timer.Start();
            }
        }

        private static void InstallRedirect(MethodInfo method,MethodInfo replacement,byte[] expected)
        {
            RuntimeHelpers.PrepareMethod(method.MethodHandle);RuntimeHelpers.PrepareMethod(replacement.MethodHandle);
            IntPtr address=method.MethodHandle.GetFunctionPointer();var prologue=new byte[expected.Length];Marshal.Copy(address,prologue,0,prologue.Length);
            for(int i=0;i<expected.Length;i++)if(prologue[i]!=expected[i])throw new NotSupportedException("Unexpected bitrate JIT entry; hook was not applied.");
            var jump=new byte[12];jump[0]=0x48;jump[1]=0xb8;Array.Copy(BitConverter.GetBytes(replacement.MethodHandle.GetFunctionPointer().ToInt64()),0,jump,2,8);jump[10]=0xff;jump[11]=0xe0;
            uint old;if(!VirtualProtect(address,(UIntPtr)jump.Length,0x40,out old))throw new System.ComponentModel.Win32Exception();
            try{Marshal.Copy(jump,0,address,jump.Length);FlushInstructionCache(Process.GetCurrentProcess().Handle,address,(UIntPtr)jump.Length);}
            finally{uint ignored;VirtualProtect(address,(UIntPtr)jump.Length,old,out ignored);}
        }
        [MethodImpl(MethodImplOptions.NoInlining|MethodImplOptions.NoOptimization)]
        private static int DesktopDispatch(int headset)
        {
            int baseline;if(!desktopStock.TryGetValue(headset,out baseline))return 120000000;
            return current.DesktopLimit(headset,baseline);
        }

        private static long Key(int headset, int codec, bool foveated) { return ((long)(uint)headset << 32) | ((long)(uint)codec << 1) | (foveated ? 1L : 0L); }
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        private static int Dispatch(int headset, int codec, bool foveated)
        {
            int baseline;
            if (!stock.TryGetValue(Key(headset,codec,foveated),out baseline)) baseline=40000000;
            var configuration=current;
            // Streamer uses its HEVC calculation for the shared H264/HEVC encoder target.
            // Select the H264 profile when ordinary H264 is actually active.
            int profileCodec=codec;
            if(configuration.Enabled && codec==2)
            {
                try { if(Convert.ToInt32(activeCodecField.GetValue(sharedSettingsField.GetValue(null)))==1)profileCodec=1; }
                catch { }
            }
            return configuration.Limit(headset,profileCodec,baseline);
        }

        public static void RefreshNow(bool notify)
        {
            if (!installed) return;
            string attemptedRevision = null;
            try
            {
                string nextRevision = BitrateConfiguration.Revision(ConfigurationPath);
                if (nextRevision == revision || nextRevision == failedRevision) return;
                attemptedRevision = nextRevision;
                var next = BitrateConfiguration.Read(ConfigurationPath);
                current = next;
                revision = nextRevision;
                failedRevision = null;
                if (notify) NotifyTargets();
                bool desktopUnsupported=false;
                if(!updatedStreamer && next.Enabled)foreach(var profile in next.Profiles.Values)if(profile.DesktopMbps!=0)desktopUnsupported=true;
                WriteStatus(!desktopUnsupported,desktopUnsupported?"Monitor bitrate overrides are unavailable on this legacy Streamer build.":null,desktopUnsupported);
                log("Bitrate profiles applied; enabled="+next.Enabled+"; connection profile="+next.Connection+"; revision="+revision+"; Quest3 ceilings="+Dispatch(1000,1,false)+","+Dispatch(1000,2,false)+","+Dispatch(1000,10,false));
            }
            catch (Exception e)
            {
                current = new BitrateConfiguration();
                if (notify) { try { NotifyTargets(); } catch { } }
                if(e is XmlException || e is InvalidDataException)failedRevision=attemptedRevision;
                revision = null;
                WriteStatus(false,e.GetBaseException().Message);
                log("Bitrate update failed; stock ceilings restored: "+e.GetBaseException().Message);
            }
        }
        private static void NotifyTargets()
        {
            var mobileType=streamer.GetType("VirtualDesktop.Mobile.SharedMobileSettings",true);
            var mobile=mobileType.BaseType.GetProperty("Default",BindingFlags.Static|BindingFlags.Public|BindingFlags.FlattenHierarchy).GetValue(null,null);
            mobileType.GetMethod("UpdateVRBitrates",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(mobile,null);
            var type=streamer.GetType("VirtualDesktop.Mobile.SharedUserSettings",true);
            var instance=type.BaseType.GetProperty("Default",BindingFlags.Static|BindingFlags.Public|BindingFlags.FlattenHierarchy).GetValue(null,null);
            type.GetMethod("OnVRBitrateLimitChanged",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(instance,new object[] { EventArgs.Empty });
            mobileType.GetMethod("UpdateDesktopBitrate",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(mobile,null);
            type.GetMethod("OnDesktopBitrateLimitChanged",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(instance,new object[]{EventArgs.Empty});
            // OculusStreamer does not subscribe to VRBitrateLimitChanged. Its existing
            // forwarding routine must also refresh any already-created encoder wrappers.
            var encoderOwner=FindEncoderOwner(mobile);
            if(encoderOwner!=null)StreamerProfile.Method(streamer.ManifestModule, updatedStreamer?0x06000424:0x0600041D).Invoke(encoderOwner,null);
        }
        private static object FindEncoderOwner(object mobile)
        {
            var handlers=mobile.GetType().GetField("HmdTypeChanged",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).GetValue(mobile) as Delegate;
            if(handlers!=null)
                foreach(var handler in handlers.GetInvocationList())
                    if(handler.Target!=null && streamer.GetType("VirtualDesktop.Streamer.OculusStreamer",true).IsInstanceOfType(handler.Target))return handler.Target;
            return null;
        }
        private static string EncoderDiagnostics(object mobile)
        {
            var owner=FindEncoderOwner(mobile);
            if(owner==null)return "none";
            var values=new List<string>();
            int[] slots=updatedStreamer?new[]{0x04000293,0x04000294,0x04000295,0x04000296}:new[]{0x0400028F,0x04000291};
            int[] rates=updatedStreamer?new[]{0x04014DB6,0x04014DB7,0x04014DB8,0x04014DB9}:new[]{0x04014DAB,0x04014DAC,0x04014DAD};
            foreach(int token in slots)
            {
                var wrapper=StreamerProfile.Field(streamer.ManifestModule, token).GetValue(owner);
                if(wrapper==null){values.Add("none");continue;}
                var parts=new List<string>();
                foreach(int rate in rates)parts.Add(StreamerProfile.Field(streamer.ManifestModule, rate).GetValue(wrapper).ToString());
                values.Add(String.Join(",",parts.ToArray())+" (NVENC "+ReadNativeRateControl(wrapper)+")");
            }
            return String.Join("|",values.ToArray());
        }
        private static void InitializeNativeDiagnostics()
        {
            // The 1.34.25 encoder chain moved the native configuration pointer behind
            // additional obfuscated hops; tracing it is not worth the fragility for a
            // debug string, so managed wrapper targets are the verified evidence there.
            nativeAverageOffset=-1;nativeMaximumOffset=-1;
            if(updatedStreamer){nativeWrapperType=null;nativeConfiguration=null;log("Native NVENC introspection is unavailable on this Streamer build; managed encoder targets are verified instead.");return;}
            Type wrapperType=null;Func<object,IntPtr> configuration=null;int average=-1,maximum=-1;
            try
            {
                var pointer=StreamerProfile.Field(streamer.ManifestModule, 0x04014F7B);
                wrapperType=pointer.DeclaringType;
                var getter=new DynamicMethod("ReadNvencConfigurationPointer",typeof(IntPtr),new[]{typeof(object)},typeof(BitrateRuntime),true);
                var il=getter.GetILGenerator();il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Castclass,wrapperType);il.Emit(OpCodes.Ldfld,pointer);il.Emit(OpCodes.Conv_I);il.Emit(OpCodes.Ret);
                configuration=(Func<object,IntPtr>)getter.CreateDelegate(typeof(Func<object,IntPtr>));
                var rate=StreamerProfile.Field(streamer.ManifestModule, 0x04014FA7);
                average=FieldOffset(rate)+FieldOffset(StreamerProfile.Field(streamer.ManifestModule, 0x04015127));
                maximum=FieldOffset(rate)+FieldOffset(StreamerProfile.Field(streamer.ManifestModule, 0x04015128));
            }
            catch(Exception e){log("Native NVENC introspection unavailable; managed encoder targets are verified instead: "+e.GetBaseException().Message);return;}
            nativeWrapperType=wrapperType;nativeConfiguration=configuration;nativeAverageOffset=average;nativeMaximumOffset=maximum;
        }
        private static int FieldOffset(FieldInfo field)
        {
            // Obfuscated structs contain duplicate field names, so Marshal.OffsetOf(name)
            // is ambiguous. Compute offsets using the verified field metadata directly.
            var method=new DynamicMethod("VerifiedFieldOffset",typeof(int),Type.EmptyTypes,typeof(BitrateRuntime),true);
            var il=method.GetILGenerator();var local=il.DeclareLocal(field.DeclaringType);
            il.Emit(OpCodes.Ldloca,local);il.Emit(OpCodes.Ldflda,field);il.Emit(OpCodes.Conv_I);
            il.Emit(OpCodes.Ldloca,local);il.Emit(OpCodes.Conv_I);il.Emit(OpCodes.Sub);il.Emit(OpCodes.Conv_I4);il.Emit(OpCodes.Ret);
            return ((Func<int>)method.CreateDelegate(typeof(Func<int>)))();
        }
        public static string ReadNativeRateControl(object wrapper)
        {
            if(nativeWrapperType==null||nativeConfiguration==null)return "unavailable";
            if(!nativeWrapperType.IsInstanceOfType(wrapper))return "not applicable";
            IntPtr pointer=nativeConfiguration(wrapper);
            if(pointer==IntPtr.Zero)return "not initialized";
            var average=new byte[4];var maximum=new byte[4];UIntPtr read;
            // Kernel-validated reads fail safely if an encoder has just been disposed.
            if(!ReadProcessMemory(Process.GetCurrentProcess().Handle,IntPtr.Add(pointer,nativeAverageOffset),average,(UIntPtr)4,out read) || read.ToUInt64()!=4 ||
               !ReadProcessMemory(Process.GetCurrentProcess().Handle,IntPtr.Add(pointer,nativeMaximumOffset),maximum,(UIntPtr)4,out read) || read.ToUInt64()!=4)return "unavailable";
            return "average="+BitConverter.ToInt32(average,0)+",maximum="+BitConverter.ToInt32(maximum,0);
        }
        // Read the real settings, rather than treating the hook's configured ceiling as
        // evidence that a connected encoder actually received that target.
        public static string CaptureDiagnostics()
        {
            var mobile=Settings("SharedMobileSettings");
            var user=Settings("SharedUserSettings");
            var shared=Settings("SharedStreamerSettings");
            return "headset="+Convert.ToInt32(Value(mobile,"HmdType"))+
                "; codec="+Value(shared,"ActiveCodec")+
                "; source="+Value(shared,"StreamingSource")+
                "; autoAdjust="+Value(shared,"AutoAdjustBitrate")+
                "; slider="+Convert.ToSingle(Value(user,"VRBitrateLimit")).ToString("R",CultureInfo.InvariantCulture)+
                "; desktopTarget="+Value(mobile,"DesktopBitrate")+
                "; measuredBandwidth="+Value(mobile,"MeasuredBandwidth")+
                "; spacewarp="+Value(mobile,"UseSpacewarp")+
                "; foveated="+Value(mobile,"FoveatedStreaming")+
                "; targets="+(updatedStreamer
                    ? Value(mobile,"H264VRBitrate")+","+Value(mobile,"H264PlusVRBitrate")+","+Value(mobile,"HevcVRBitrate")+","+Value(mobile,"AV1VRBitrate")
                    : Value(mobile,"VRBitrate")+","+Value(mobile,"H264PlusVRBitrate")+","+Value(mobile,"AV1VRBitrate"))+
                "; encoderTargets="+EncoderDiagnostics(mobile);
        }
        private static object Settings(string name)
        {
            var type=streamer.GetType("VirtualDesktop.Mobile."+name,true);
            return type.BaseType.GetProperty("Default",BindingFlags.Static|BindingFlags.Public|BindingFlags.FlattenHierarchy).GetValue(null,null);
        }
        private static object Value(object instance,string name)
        {
            return instance.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.Public).GetValue(instance,null);
        }
        private static void ReportDiagnostics()
        {
            if(DateTime.UtcNow<nextDiagnostics)return;
            nextDiagnostics=DateTime.UtcNow.AddSeconds(5);
            try
            {
                string snapshot=CaptureDiagnostics();
                if(snapshot!=lastDiagnostics){log("Bitrate live settings: "+snapshot);lastDiagnostics=snapshot;}
            }
            catch(Exception e)
            {
                string error="unavailable: "+e.GetBaseException().Message;
                if(error!=lastDiagnostics){log("Bitrate live settings "+error);lastDiagnostics=error;}
            }
        }
        private static void WriteStatus(bool success, string error, bool unsupported=false)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatusPath));
                string temp=StatusPath+".tmp";
                using(var writer=XmlWriter.Create(temp,new XmlWriterSettings { Indent=true }))
                {
                    writer.WriteStartElement("BitrateStatus"); writer.WriteAttributeString("version","1");
                    writer.WriteAttributeString("processId",Process.GetCurrentProcess().Id.ToString());
                    writer.WriteAttributeString("startedUtcTicks",Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks.ToString());
                    writer.WriteAttributeString("revision",revision??"invalid"); writer.WriteAttributeString("enabled",current.Enabled?"true":"false");
                    writer.WriteAttributeString("ready",success?"true":"false"); if(error!=null)writer.WriteAttributeString("error",error);
                    if(unsupported)writer.WriteAttributeString("unsupported","true");
                    writer.WriteEndElement();
                }
                if(File.Exists(StatusPath))File.Replace(temp,StatusPath,StatusPath+".bak");else File.Move(temp,StatusPath);
            }
            catch(Exception e) { log("Could not write bitrate status: "+e.Message); }
        }
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool VirtualProtect(IntPtr address,UIntPtr size,uint protect,out uint old);
        [DllImport("kernel32.dll")] private static extern bool FlushInstructionCache(IntPtr process,IntPtr address,UIntPtr size);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool ReadProcessMemory(IntPtr process,IntPtr address,byte[] buffer,UIntPtr size,out UIntPtr read);
    }
}
