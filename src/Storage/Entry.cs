using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;

namespace DayJournal.Storage
{
    // Stored PNGs are referenced by id. Only newly attached pictures have an in-memory payload.
    internal sealed class Photo
    {
        public string Id { get; }
        public string Hash { get; }
        public byte[]? Pending { get; }
        public string Path => "assets/images/" + Id + ".png";
        public Photo(string id, string hash, byte[]? pending = null)
        {
            Id = id;
            Hash = hash;
            Pending = pending;
        }
        public static Photo Create(byte[] png)
        {
            using var sha = SHA256.Create();
            return new Photo(Guid.NewGuid().ToString("N"), Convert.ToBase64String(sha.ComputeHash(png)), png);
        }
        public Photo Stored() => Pending == null ? this : new Photo(Id, Hash);
    }

    internal sealed class Entry
    {
        public DateTime Day { get; }
        public string? FileName { get; }
        public string? Revision { get; }
        public DateTimeOffset? CreatedAt { get; }
        public DateTimeOffset? SavedAt { get; }
        public string Text { get; }
        public IReadOnlyList<Photo> Photos { get; }

        public Entry(DateTime day, string text = "", IEnumerable<Photo>? photos = null,
            string? fileName = null, string? revision = null, DateTimeOffset? createdAt = null,
            DateTimeOffset? savedAt = null)
        {
            Day = day.Date;
            FileName = fileName;
            Revision = revision;
            CreatedAt = createdAt;
            SavedAt = savedAt;
            Text = text;
            Photos = photos?.ToArray() ?? Array.Empty<Photo>();
        }
        public Entry Edit(string body, IEnumerable<Photo> photos, DateTimeOffset firstEdit)
            => new Entry(Day, body, photos, FileName, Revision, CreatedAt ?? firstEdit, SavedAt);
        public Entry Relocate(string name) => new Entry(Day, Text, Photos, name, Revision, CreatedAt, SavedAt);
        public Entry Commit(string name, string revision, DateTimeOffset stamp)
            => new Entry(Day, Text, Photos.Select(p => p.Stored()), name, revision, CreatedAt ?? stamp, stamp);
    }

    // MDZ 1.1.0 fields stay at the root. The distinction between "for" and "written at"
    // belongs to a namespaced extension, independent of the file's name and timestamps.
    [DataContract]
    internal sealed class Manifest
    {
        [DataMember(Order = 0, IsRequired = true)] public string version = "1.1.0";
        [DataMember(Order = 1, IsRequired = true)] public string title = "";
        [DataMember(Order = 2)] public string date = "";
        [DataMember(Order = 3)] public string filename = "";
        [DataMember(Order = 4, IsRequired = true)] public List<Asset> assets = new List<Asset>();
        [DataMember(Order = 5, Name = "x-dayJournal", IsRequired = true)] public JournalInfo journal = new JournalInfo();
    }

    [DataContract]
    internal sealed class JournalInfo
    {
        [DataMember(Order = 0)] public int format = 1;
        [DataMember(Order = 1, IsRequired = true)] public string entryDate = "";
        [DataMember(Order = 2, IsRequired = true)] public string createdAt = "";
        [DataMember(Order = 3, IsRequired = true)] public string savedAt = "";
        [DataMember(Order = 4, IsRequired = true)] public string markdownSha256 = "";
    }

    [DataContract]
    internal sealed class Asset
    {
        [DataMember(Order = 0, IsRequired = true)] public string id = "";
        [DataMember(Order = 1, IsRequired = true)] public string path = "";
        [DataMember(Order = 2, IsRequired = true)] public string type = "image";
        [DataMember(Order = 3)] public string alt = "";
        [DataMember(Name = "x-sha256", Order = 4, IsRequired = true)] public string sha256 = "";
    }

    internal sealed class ArchiveProblem : IOException
    {
        public ArchiveProblem(string message) : base(message) { }
    }
}
