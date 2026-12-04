using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace VirtualDesktop.Unlock
{
    public sealed class ScreenshotSession
    {
        public string Key, Name;
        public DateTime StartUtc, EndUtc;
        public ScreenshotSession(string key,string name,DateTime start,DateTime end)
        { Key=key;Name=name;StartUtc=start;EndUtc=end; }
    }
    public sealed class ScreenshotNaming
    {
        private readonly object gate=new object();
        private readonly List<ScreenshotSession> sessions=new List<ScreenshotSession>();
        private readonly string historyPath;
        private static readonly Regex FileName=new Regex(@"\AVirtualDesktop\.Android-(\d{8}-\d{6})(?:[-_.][\p{L}\p{N}_.-]+)?\.(?:jpg|jpeg|png)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private static readonly Regex Reserved=new Regex(@"\A(?:con|prn|aux|nul|com[1-9]|lpt[1-9])\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        public ScreenshotNaming(string historyPath) { this.historyPath=historyPath;Load(); }
        public static bool IsScreenshotPath(string path) { return path!=null&&FileName.IsMatch(Path.GetFileName(path)); }
        public static string DefaultHistoryPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Virtual Desktop Unlock","ScreenshotSessions.xml"); } }
        public static string GamePrefix(string name)
        {
            if(String.IsNullOrWhiteSpace(name))return null;
            var output=new StringBuilder();bool separator=false;
            foreach(char c in name.Normalize(NormalizationForm.FormC).ToLowerInvariant())
            {
                if(Char.IsControl(c)||Path.GetInvalidFileNameChars().Contains(c)||Char.IsWhiteSpace(c)) { separator=output.Length>0;continue; }
                if(separator&&output.Length<80)output.Append('-');separator=false;
                if(output.Length<80)output.Append(c);
            }
            string value=output.ToString().Trim(' ','.','-');
            if(value.Length==0)return null;
            if(Char.IsHighSurrogate(value[value.Length-1]))value=value.Substring(0,value.Length-1);
            return Reserved.IsMatch(value.Split('.')[0])?"game-"+value:value;
        }
        public void Record(string key,string name,DateTime startUtc,DateTime endUtc)
        {
            string prefix=GamePrefix(name);
            if(prefix==null||startUtc.Kind!=DateTimeKind.Utc||endUtc.Kind!=DateTimeKind.Utc||endUtc<startUtc)throw new InvalidDataException("Invalid screenshot game session.");
            lock(gate)
            {
                sessions.RemoveAll(s=>s.Key==key);
                sessions.Add(new ScreenshotSession(key,prefix,startUtc,endUtc));
                sessions.RemoveAll(s=>s.EndUtc<DateTime.UtcNow.AddDays(-90));
                sessions.Sort((a,b)=>a.StartUtc.CompareTo(b.StartUtc));
                if(sessions.Count>2000)sessions.RemoveRange(0,sessions.Count-2000);
                Save();
            }
        }
        public void Remove(string key) { lock(gate) { if(sessions.RemoveAll(s=>s.Key==key)>0)Save(); } }
        public string NamedPath(string originalPath,DateTime nowUtc,TimeZoneInfo headsetZone)
        {
            var match=FileName.Match(Path.GetFileName(originalPath));
            DateTime local;
            if(!match.Success||!DateTime.TryParseExact(match.Groups[1].Value,"yyyyMMdd-HHmmss",CultureInfo.InvariantCulture,DateTimeStyles.None,out local)||
                headsetZone.IsInvalidTime(local)||headsetZone.IsAmbiguousTime(local))return null;
            DateTime capture=TimeZoneInfo.ConvertTimeToUtc(local,headsetZone);
            if(capture>nowUtc.AddSeconds(5)||capture<nowUtc.AddDays(-90))return null;
            string[] matches;
            lock(gate)matches=sessions.Where(s=>capture>=FloorSecond(s.StartUtc)&&capture<=s.EndUtc).Select(s=>s.Name).Distinct(StringComparer.Ordinal).ToArray();
            if(matches.Length!=1)return null;
            string folder=Path.GetDirectoryName(originalPath);
            if(String.IsNullOrEmpty(folder)||!Path.IsPathRooted(originalPath))return null;
            string named=Path.Combine(folder,matches[0]+Path.GetFileName(originalPath).Substring("VirtualDesktop.Android".Length));
            return named.Length>Math.Max(240,originalPath.Length)?null:named;
        }
        private static DateTime FloorSecond(DateTime time) { return new DateTime(time.Ticks-time.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc); }
        public static string SaveNew(string path,byte[] bytes)
        {
            string folder=Path.GetDirectoryName(path),stem=Path.GetFileNameWithoutExtension(path),extension=Path.GetExtension(path);
            for(int i=0;i<10000;i++)
            {
                string candidate=i==0?path:Path.Combine(folder,stem+"-"+(i+1).ToString(CultureInfo.InvariantCulture)+extension);
                FileStream stream;
                try { stream=new FileStream(candidate,FileMode.CreateNew,FileAccess.Write,FileShare.None); }
                catch(IOException) { if(File.Exists(candidate))continue;throw; }
                try { using(stream)stream.Write(bytes,0,bytes.Length); }
                catch { try { File.Delete(candidate); } catch(IOException) { } throw; }
                return candidate;
            }
            throw new IOException("Too many screenshots with the same filename.");
        }
        private void Load()
        {
            if(!File.Exists(historyPath))return;
            using(var reader=XmlReader.Create(historyPath,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1024*1024}))
            {
                reader.MoveToContent();if(reader.Name!="ScreenshotSessions"||reader.GetAttribute("version")!="1")throw new InvalidDataException("Invalid screenshot session history.");
                while(reader.Read())if(reader.NodeType==XmlNodeType.Element)
                {
                    DateTime start,end;string key=reader.GetAttribute("key"),name=reader.GetAttribute("name");
                    if(reader.Name!="Session"||reader.Depth!=1||sessions.Count>=2000||String.IsNullOrEmpty(key)||key.Length>100||String.IsNullOrEmpty(name)||name!=GamePrefix(name)||
                        !DateTime.TryParse(reader.GetAttribute("start"),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out start)||
                        !DateTime.TryParse(reader.GetAttribute("end"),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out end)||
                        start.Kind!=DateTimeKind.Utc||end.Kind!=DateTimeKind.Utc||end<start)throw new InvalidDataException("Invalid screenshot session history.");
                    sessions.Add(new ScreenshotSession(key,name,start,end));
                }
            }
        }
        private void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(historyPath)));
            string temp=historyPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var writer=XmlWriter.Create(temp,new XmlWriterSettings {Indent=true}))
                {
                    writer.WriteStartElement("ScreenshotSessions");writer.WriteAttributeString("version","1");
                    foreach(var s in sessions)
                    { writer.WriteStartElement("Session");writer.WriteAttributeString("key",s.Key);writer.WriteAttributeString("name",s.Name);writer.WriteAttributeString("start",s.StartUtc.ToString("O",CultureInfo.InvariantCulture));writer.WriteAttributeString("end",s.EndUtc.ToString("O",CultureInfo.InvariantCulture));writer.WriteEndElement(); }
                    writer.WriteEndElement();
                }
                if(File.Exists(historyPath))File.Replace(temp,historyPath,null);else File.Move(temp,historyPath);
            }
            finally { if(File.Exists(temp))File.Delete(temp); }
        }
    }
}
