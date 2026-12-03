using System.Text;

namespace SteamVRLibrary;

internal sealed record ControllerOffset(float X = 0, float Y = 0, float Z = 0, float Pitch = 0, float Yaw = 0, float Roll = 0)
{
    internal float[] Values => [X, Y, Z, Pitch, Yaw, Roll];
    internal void Validate()
    {
        if (Values.Where((v, i) => !float.IsFinite(v) || Math.Abs(v) > (i < 3 ? 1 : 180)).Any())
            throw new InvalidDataException("Invalid controller offset.");
    }
}

internal sealed record ControllerOffsets(bool Enabled = false, ControllerOffset? Left = null, ControllerOffset? Right = null)
{
    internal static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Virtual Desktop Unlock", "Controllers");
    internal static string ProfilePath(Game game, string directory) => Path.Combine(directory,
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(game.Id))) + ".dat");

    internal static ControllerOffsets Load(Game game, string? directory = null)
    {
        string path = ProfilePath(game, directory ?? DirectoryPath);
        if (!File.Exists(path)) return new();
        var profile = VirtualDesktop.Unlock.ControllerOffsetProfile.Read(path, true);
        ControllerOffset ConvertOffset(VirtualDesktop.Unlock.ControllerPoseOffset o) => new(o.X, o.Y, o.Z, o.Pitch, o.Yaw, o.Roll);
        var result = new ControllerOffsets(profile.Enabled, ConvertOffset(profile.Left), ConvertOffset(profile.Right));
        return result;
    }

    internal void Save(Game game, string? directory = null)
    {
        var left = Left ?? new(); var right = Right ?? new();
        left.Validate(); right.Validate();
        string target = Path.GetFullPath(game.IsCustom ? game.ExecutablePath! : game.InstallDirectory).TrimEnd('\\') + (game.IsCustom ? "" : "\\");
        directory ??= DirectoryPath;
        Directory.CreateDirectory(directory);
        string path = ProfilePath(game, directory), temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new BinaryWriter(File.Create(temp), Encoding.Unicode))
            {
                writer.Write(VirtualDesktop.Unlock.ControllerOffsetProfile.Magic); writer.Write(Enabled ? 1u : 0u);
                writer.Write((uint)target.Length); writer.Write(Encoding.Unicode.GetBytes(target));
                foreach (float value in left.Values.Concat(right.Values)) writer.Write(value);
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
