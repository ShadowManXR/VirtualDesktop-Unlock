using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using VirtualDesktop.Unlock;

namespace VirtualDesktop.LibraryOverrides
{
    internal static class ControllerOffsetRuntime
    {
        private static readonly object gate = new object();
        private static Action<string> log;
        private static Timer timer;
        private static Session session;
        private static ControllerOffsetProfile active;
        private static int polling;
        private static long leftFrames, rightFrames;
        private static string ConfigurationDirectory { get { return Environment.GetEnvironmentVariable("VD_CONTROLLER_OFFSETS_DIRECTORY") ?? ControllerOffsetProfile.DefaultDirectory; } }
        internal sealed class Session
        {
            internal readonly ControllerOffsetProfile Profile;
            internal readonly Stopwatch Age = Stopwatch.StartNew();
            internal TimeSpan? Seen;
            internal bool Reported;
            internal Session(ControllerOffsetProfile profile) { Profile = profile; }
        }
        internal static void Initialize(Action<string> logger)
        {
            log = logger;
            if (timer == null) timer = new Timer(Poll, null, 500, 500);
        }
        internal static Session BeginLaunch(int platform, ulong id)
        {
            if (timer == null) return null;
            lock (gate)
            {
                CancelLocked();
                // The app currently exposes profiles for Steam/cache and custom
                // game identities. A profile must exist; runtime choice is irrelevant.
                string path = ControllerOffsetProfile.ProfilePath(ConfigurationDirectory, id.ToString(CultureInfo.InvariantCulture));
                if ((platform != 0 && platform != 1) || id == 0 || !File.Exists(path)) return null;
                try
                {
                    var profile = ControllerOffsetProfile.Read(path, false);
                    if (!profile.Enabled) return null;
                    session = new Session(profile);
                    Interlocked.Exchange(ref leftFrames, 0); Interlocked.Exchange(ref rightFrames, 0);
                    Volatile.Write(ref active, profile);
                    log("Controller offsets armed before launch; platform=" + platform + "; game=" + id + "; target=" + profile.Target + "; backend=Streamer DriverData (SteamVR + VDXR).");
                    return session;
                }
                catch (Exception error) { log("Controller offsets unavailable: " + error.GetBaseException().Message); return null; }
            }
        }
        internal static async Task ObserveLaunch(Session started, Task launch)
        {
            try { await launch.ConfigureAwait(false); }
            catch { Cancel(started); throw; }
        }
        internal static void Cancel(Session started)
        { lock (gate) { if (session == started) CancelLocked(); } }
        private static void CancelLocked()
        {
            Volatile.Write(ref active, null);
            if (session != null && log != null) log("Controller offsets cleared; adjusted frames: left=" + Interlocked.Read(ref leftFrames) + ", right=" + Interlocked.Read(ref rightFrames) + ".");
            session = null;
        }
        private static void Poll(object unused)
        {
            if (Interlocked.Exchange(ref polling, 1) != 0) return;
            try
            {
                Session current; lock (gate) current = session;
                if (current == null) return;
                bool running = SteamGameLifetime.RunningTargets(new[] { current.Profile.Target }).Count != 0;
                lock (gate)
                {
                    if (session != current) return;
                    if (!current.Reported && (Interlocked.Read(ref leftFrames) != 0 || Interlocked.Read(ref rightFrames) != 0))
                    {
                        current.Reported = true;
                        log("Controller offsets active in Streamer tracking publication.");
                    }
                    var age = current.Age.Elapsed;
                    if (running) current.Seen = age;
                    else if (current.Seen.HasValue ? age - current.Seen.Value >= TimeSpan.FromSeconds(2) : age >= TimeSpan.FromSeconds(45)) CancelLocked();
                }
            }
            catch (Exception error) { lock (gate) CancelLocked(); log("Controller offset lifetime check failed: " + error.GetBaseException().Message); }
            finally { Volatile.Write(ref polling, 0); }
        }
        private static void Apply(ref float qx,ref float qy,ref float qz,ref float qw,
            ref float px,ref float py,ref float pz,ref float vx,ref float vy,ref float vz,
            ref float ax,ref float ay,ref float az,float wx,float wy,float wz,int tracked,int hand)
        {
            var profile = Volatile.Read(ref active);
            if (profile == null || tracked == 0) return;
            var offset = hand == 0 ? profile.Left : profile.Right;
            if (offset.Apply(ref qx,ref qy,ref qz,ref qw,ref px,ref py,ref pz,ref vx,ref vy,ref vz,ref ax,ref ay,ref az,wx,wy,wz))
            {
                // No disk I/O, reflection or allocations on the tracking thread.
                if (hand == 0) Interlocked.Increment(ref leftFrames); else Interlocked.Increment(ref rightFrames);
            }
        }
        private static FieldInfo[] Fields(Type type)
        {
            if (!type.IsValueType || (!type.IsLayoutSequential && !type.IsExplicitLayout)) throw new NotSupportedException("Controller tracking structure is not sequential.");
            return type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).OrderBy(Offset).ToArray();
        }
        private static int Offset(FieldInfo field)
        {
            // Obfuscation reuses field names for different types, so name-based
            // Marshal.OffsetOf is ambiguous. Compute the CLR offset by token.
            var method = new DynamicMethod("VDUnlockFieldOffset",typeof(int),Type.EmptyTypes,typeof(ControllerOffsetRuntime),true);
            var il=method.GetILGenerator();var local=il.DeclareLocal(field.DeclaringType);
            il.Emit(OpCodes.Ldloca,local);il.Emit(OpCodes.Ldflda,field);il.Emit(OpCodes.Conv_I);
            il.Emit(OpCodes.Ldloca,local);il.Emit(OpCodes.Conv_I);il.Emit(OpCodes.Sub);il.Emit(OpCodes.Conv_I4);il.Emit(OpCodes.Ret);
            return ((Func<int>)method.CreateDelegate(typeof(Func<int>)))();
        }
        private static FieldInfo[] Components(Type type, string name, int count)
        {
            var fields = Fields(type);
            if (type.FullName != "Xenko.Core.Mathematics." + name || fields.Length != count || Marshal.SizeOf(type) != count * 4 ||
                fields.Where((f,i) => f.FieldType != typeof(float) || Offset(f)!=i*4 || f.Name != "XYZW"[i].ToString()).Any())
                throw new NotSupportedException("Controller vector/quaternion layout changed.");
            return fields;
        }
        internal static DynamicMethod CreatePublisher(FieldInfo output)
        {
            var frame = output.FieldType; var fields = Fields(frame);
            if (fields.Length != 3 || fields[1].FieldType != fields[2].FieldType ||
                Offset(fields[1])!=56 || Offset(fields[2])!=124 || Marshal.SizeOf(frame)!=192)
                throw new NotSupportedException("Controller tracking frame layout changed.");
            var pose = fields[1].FieldType; var members = Fields(pose);
            if (members.Length != 7 || Marshal.SizeOf(pose)!=68 || members[5].FieldType.IsEnum == false || Enum.GetUnderlyingType(members[5].FieldType)!=typeof(byte) || members[6].FieldType!=typeof(sbyte))
                throw new NotSupportedException("Controller pose layout changed.");
            int[] positions = {0,16,28,40,52,64,65};
            // Verified in the supported LibOVR DriverData converter: raw 0x1c
            // becomes PoseState.LinearVelocity (0x28), raw 0x28 becomes
            // LinearAcceleration (0x40), and raw 0x34 is inverse-rotated by
            // the pose quaternion into PoseState.AngularVelocity (0x1c).
            for (int i=0;i<members.Length;i++) if(Offset(members[i])!=positions[i]) throw new NotSupportedException("Controller motion field offsets changed.");
            var quaternion=Components(members[0].FieldType,"Quaternion",4);
            var vectors=Components(members[1].FieldType,"Vector3",3);
            if(members.Skip(1).Take(4).Any(f=>f.FieldType!=members[1].FieldType))throw new NotSupportedException("Controller motion field types changed.");
            var publisher=new DynamicMethod("VDUnlockPublishTracking",typeof(void),new[]{output.DeclaringType.MakePointerType(),frame},typeof(ControllerOffsetRuntime),true);
            var il=publisher.GetILGenerator();
            for(int hand=0;hand<2;hand++)
            {
                for(int member=0;member<5;member++)
                    foreach(var component in member==0?quaternion:vectors)
                    {
                        il.Emit(OpCodes.Ldarga_S,(byte)1);il.Emit(OpCodes.Ldflda,fields[hand+1]);il.Emit(OpCodes.Ldflda,members[member]);
                        il.Emit(member==4?OpCodes.Ldfld:OpCodes.Ldflda,component);
                    }
                il.Emit(OpCodes.Ldarga_S,(byte)1);il.Emit(OpCodes.Ldflda,fields[hand+1]);il.Emit(OpCodes.Ldfld,members[5]);il.Emit(OpCodes.Conv_I4);
                il.Emit(OpCodes.Ldc_I4,hand);il.Emit(OpCodes.Call,typeof(ControllerOffsetRuntime).GetMethod("Apply",BindingFlags.NonPublic|BindingFlags.Static));
            }
            il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Stfld,output);il.Emit(OpCodes.Ret);
            return publisher;
        }
    }
}
