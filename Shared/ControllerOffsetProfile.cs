using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace VirtualDesktop.Unlock
{
    // Version 2 belongs exclusively to the Streamer backend. The old OpenXR
    // layer only understands version 1, preventing corrections being doubled.
    public sealed class ControllerOffsetProfile
    {
        public const uint Magic = 0x56444332;
        public readonly bool Enabled;
        public readonly string Target;
        public readonly ControllerPoseOffset Left, Right;
        public ControllerOffsetProfile(bool enabled, string target, ControllerPoseOffset left, ControllerPoseOffset right)
        { Enabled = enabled; Target = target; Left = left; Right = right; }
        public static string DefaultDirectory { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Virtual Desktop Unlock", "Controllers"); } }
        public static string ProfilePath(string directory, string id)
        {
            using (var sha = SHA256.Create())
                return Path.Combine(directory, BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-", "") + ".dat");
        }
        public static ControllerOffsetProfile Read(string path, bool allowLegacy)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var reader = new BinaryReader(file, Encoding.Unicode))
            {
                uint magic = reader.ReadUInt32();
                if (magic != Magic && !(allowLegacy && magic == 0x56444331)) throw new InvalidDataException("Unsupported controller profile version. Open Controllers and save the preset again.");
                uint enabled = reader.ReadUInt32(), count = reader.ReadUInt32();
                if (enabled > 1 || count == 0 || count > 32768 || file.Length != 12 + count * 2 + 48)
                    throw new InvalidDataException("Invalid controller profile.");
                string target = Encoding.Unicode.GetString(reader.ReadBytes((int)count * 2));
                if (target.IndexOf('\0') >= 0 || !Path.IsPathRooted(target) || !String.Equals(Path.GetFullPath(target), target, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid controller profile path.");
                var left = ReadOffset(reader); var right = ReadOffset(reader);
                return new ControllerOffsetProfile(enabled == 1, target, left, right);
            }
        }
        private static ControllerPoseOffset ReadOffset(BinaryReader reader)
        { return new ControllerPoseOffset(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()); }
    }

    public sealed class ControllerPoseOffset
    {
        public readonly float X, Y, Z, Pitch, Yaw, Roll;
        private readonly Q rotation;
        public ControllerPoseOffset(float x, float y, float z, float pitch, float yaw, float roll)
        {
            float[] values = { x, y, z, pitch, yaw, roll };
            for (int i = 0; i < values.Length; i++)
                if (!Finite(values[i]) || Math.Abs(values[i]) > (i < 3 ? 1 : 180)) throw new InvalidDataException("Invalid controller offset.");
            X = x; Y = y; Z = z; Pitch = pitch; Yaw = yaw; Roll = roll;
            double half = Math.PI / 360, px = pitch * half, py = yaw * half, pz = roll * half;
            double cx = Math.Cos(px), sx = Math.Sin(px), cy = Math.Cos(py), sy = Math.Sin(py), cz = Math.Cos(pz), sz = Math.Sin(pz);
            rotation = new Q((float)(sx*cy*cz+cx*sy*sz), (float)(cx*sy*cz-sx*cy*sz), (float)(cx*cy*sz-sx*sy*cz), (float)(cx*cy*cz+sx*sy*sz));
        }
        public static bool Finite(float value) { return !Single.IsNaN(value) && !Single.IsInfinity(value); }
        private struct V
        {
            internal float X, Y, Z;
            internal V(float x, float y, float z) { X=x; Y=y; Z=z; }
            internal static V Cross(V a, V b) { return new V(a.Y*b.Z-a.Z*b.Y, a.Z*b.X-a.X*b.Z, a.X*b.Y-a.Y*b.X); }
            internal V Add(V b) { return new V(X+b.X,Y+b.Y,Z+b.Z); }
            internal V Scale(float s) { return new V(X*s,Y*s,Z*s); }
            internal bool Valid { get { return Finite(X)&&Finite(Y)&&Finite(Z); } }
        }
        private struct Q
        {
            internal float X,Y,Z,W;
            internal Q(float x,float y,float z,float w) { X=x;Y=y;Z=z;W=w; }
            internal Q Multiply(Q b) { return new Q(W*b.X+X*b.W+Y*b.Z-Z*b.Y, W*b.Y-X*b.Z+Y*b.W+Z*b.X, W*b.Z+X*b.Y-Y*b.X+Z*b.W, W*b.W-X*b.X-Y*b.Y-Z*b.Z); }
            internal V Rotate(V v) { V u=new V(X,Y,Z),cross=V.Cross(u,v);return v.Add(cross.Scale(2*W)).Add(V.Cross(u,cross).Scale(2)); }
        }
        // Raw DriverData uses world-space linear velocity/acceleration and
        // world-space angular velocity. LibOVR later converts omega to local axes.
        // There is no raw angular acceleration field: retain the supplied linear
        // acceleration and add the known centripetal term, without inventing alpha.
        public bool Apply(ref float qx,ref float qy,ref float qz,ref float qw,
            ref float px,ref float py,ref float pz,ref float vx,ref float vy,ref float vz,
            ref float ax,ref float ay,ref float az,float wx,float wy,float wz)
        {
            float norm=qx*qx+qy*qy+qz*qz+qw*qw;
            V p=new V(px,py,pz),v=new V(vx,vy,vz),a=new V(ax,ay,az),w=new V(wx,wy,wz);
            if (!Finite(norm)||norm<.9f||norm>1.1f||!p.Valid||!v.Valid||!a.Valid||!w.Valid) return false;
            if (X==0&&Y==0&&Z==0&&Pitch==0&&Yaw==0&&Roll==0) return true;
            float inverse=1f/(float)Math.Sqrt(norm);Q q=new Q(qx*inverse,qy*inverse,qz*inverse,qw*inverse);
            V delta=q.Rotate(new V(X,Y,Z)), tangent=V.Cross(w,delta);
            p=p.Add(delta);v=v.Add(tangent);a=a.Add(V.Cross(w,tangent));Q output=q.Multiply(rotation);
            if (!p.Valid||!v.Valid||!a.Valid) return false;
            qx=output.X;qy=output.Y;qz=output.Z;qw=output.W;
            px=p.X;py=p.Y;pz=p.Z;vx=v.X;vy=v.Y;vz=v.Z;ax=a.X;ay=a.Y;az=a.Z;
            return true;
        }
    }
}
