using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace DayJournal.Storage
{
    [DataContract]
    internal sealed class Preferences
    {
        [DataMember] public bool Animate = true;
        // The old Font option selected the entire line. Older files default to
        // Song for Chinese while preserving the saved size, ruling and motion.
        [DataMember] public int ChineseFont;
        [DataMember] public int Size = 22;
        [DataMember] public bool Rules = true;

        private static string Location(string folder) => Path.Combine(folder,"preferences.json");

        public static Preferences Load(string folder)
        {
            if (File.Exists(Location(folder)))
            {
                try
                {
                    using var source = File.OpenRead(Location(folder));
                    if (source.Length > 4096) return new Preferences();
                    var prefs = (Preferences?)new DataContractJsonSerializer(typeof(Preferences)).ReadObject(source);
                    if (prefs != null && prefs.ChineseFont >= 0 && prefs.ChineseFont < 3 && prefs.Size >= 16 && prefs.Size <= 30) return prefs;
                }
                catch (Exception ex) when (ex is IOException || ex is SerializationException || ex is UnauthorizedAccessException) { }
            }
            return new Preferences();
        }

        public void Save(string folder)
        {
            string path = Location(folder);
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = File.Open(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    new DataContractJsonSerializer(typeof(Preferences)).WriteObject(output, this);
                if (File.Exists(path)) File.Replace(tmp,path,null);
                else File.Move(tmp,path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
