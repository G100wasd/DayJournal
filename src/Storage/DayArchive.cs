using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace DayJournal.Storage
{
    internal static class DayArchive
    {
        public const string Extension = ".dayJournal";
        public const int MaxPhotos = 60;
        public const int MaxPhotoBytes = 48 * 1024 * 1024;
        public const int MaxAllPhotos = 192 * 1024 * 1024;
        private const int MaxMarkdown = 4 * 1024 * 1024;
        private const int MaxManifest = 128 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private static void Check(bool valid, string why)
        {
            if (!valid) throw new InvalidDataException(why);
        }

        private static string Digest(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(bytes));
        }

        public static string Revision(Stream stream)
        {
            using var sha = SHA256.Create();
            stream.Position = 0;
            string hash = Convert.ToBase64String(sha.ComputeHash(stream));
            stream.Position = 0;
            return hash;
        }

        public static FileStream OpenFile(string path, bool pin = false)
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, pin ? FileShare.Read : FileShare.Read | FileShare.Delete);
            if (file.Length <= MaxAllPhotos + MaxMarkdown + 1024 * 1024) return file;
            file.Dispose();
            throw new InvalidDataException("文件超出单篇容量上限。");
        }

        private static DateTimeOffset ParseTime(string value)
        {
            Check(DateTimeOffset.TryParseExact(value, "o", JournalDate.Invariant, DateTimeStyles.None, out var time),
                "日记的时间信息不完整。");
            return time;
        }

        private static ZipArchiveEntry Get(ZipArchive zip, string name, int max)
        {
            var member = zip.GetEntry(name) ?? throw new InvalidDataException("缺少文件 " + name);
            Check(member.Length >= 0 && member.Length <= max, "文件内容超出限制。");
            return member;
        }

        private static byte[] ReadBytes(ZipArchiveEntry member)
        {
            using var src = member.Open();
            byte[] bytes = new byte[checked((int)member.Length)];
            int read = 0;
            while (read < bytes.Length)
            {
                int n = src.Read(bytes, read, bytes.Length - read);
                if (n == 0) throw new InvalidDataException("文件内容不完整。");
                read += n;
            }
            Check(src.ReadByte() < 0, "文件长度错误。");
            return bytes;
        }

        // This is a deliberately narrow local subset of MDZ. No archive paths are extracted.
        private static Manifest ReadManifest(ZipArchive zip, out DateTime date)
        {
            Check(zip.Entries.Count >= 2 && zip.Entries.Count <= 2 + MaxPhotos, "包内文件数量异常。");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var member in zip.Entries)
                Check(names.Add(member.FullName), "压缩包包含重复文件。");

            using var json = new MemoryStream(ReadBytes(Get(zip, "manifest.json", MaxManifest)), false);
            var manifest = (Manifest?)new DataContractJsonSerializer(typeof(Manifest)).ReadObject(json);
            if (manifest == null || manifest.journal == null || manifest.assets == null ||
                manifest.journal.format != 1 || manifest.version != "1.1.0" || manifest.title == null)
                throw new InvalidDataException("无法识别这个日记版本。");
            var info = manifest.journal;
            Check(JournalDate.TryKey(info.entryDate, out date), "日记日期无效。");
            ParseTime(info.createdAt);
            ParseTime(info.savedAt);
            Get(zip, "index.md", MaxMarkdown);
            Check(manifest.assets.Count + 2 == zip.Entries.Count, "图片清单与文件不一致。");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var item in manifest.assets)
            {
                if (item == null || item.type != "image" || !Guid.TryParseExact(item.id, "N", out Guid id) ||
                    id.ToString("N") != item.id || !ids.Add(item.id) ||
                    item.path != "assets/images/" + item.id + ".png" || item.sha256 == null)
                    throw new InvalidDataException("图片编号或路径无效。");
                total += Get(zip, item.path, MaxPhotoBytes).Length;
            }
            Check(total <= MaxAllPhotos, "一篇日记的图片总量不能超过 192 MiB。");
            return manifest;
        }

        // The calendar only reads short manifests, never decompresses photographs or bodies.
        public static DateTime ReadDate(string path)
        {
            using var file = OpenFile(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            ReadManifest(zip, out var day);
            return day;
        }

        private static string ImageLinks(IEnumerable<Photo> photos)
        {
            var suffix = new StringBuilder();
            int i = 0;
            foreach (var photo in photos)
            {
                if (i == 0) suffix.Append("\n\n<!-- dayJournal:photos -->\n");
                suffix.Append("\n![照片 ").Append((++i).ToString(JournalDate.Invariant))
                    .Append("](./").Append(photo.Path).Append(")\n");
            }
            return suffix.ToString();
        }

        public static Entry Read(string path, bool searchOnly = false)
        {
            using var file = OpenFile(path);
            string? revision = searchOnly ? null : Revision(file);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            Manifest doc = ReadManifest(zip, out var day);
            var photos = doc.assets.Select(a => new Photo(a.id, a.sha256)).ToArray();
            var md = ReadBytes(Get(zip, "index.md", MaxMarkdown));
            Check(doc.journal.markdownSha256 == Digest(md), "正文校验失败，已阻止覆盖。");
            string markdown = Utf8.GetString(md);
            string suffix = ImageLinks(photos);
            Check(markdown.EndsWith(suffix, StringComparison.Ordinal), "日记内的照片引用不完整。");
            return new Entry(day, markdown.Substring(0, markdown.Length - suffix.Length), photos,
                Path.GetFileName(path), revision, ParseTime(doc.journal.createdAt), ParseTime(doc.journal.savedAt));
        }

        public static byte[] ReadPhoto(string path, Photo photo)
        {
            if (photo.Pending != null) return photo.Pending;
            using var file = OpenFile(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var bytes = ReadBytes(Get(zip, photo.Path, MaxPhotoBytes));
            Check(Digest(bytes) == photo.Hash, "图片校验失败。");
            CheckPng(bytes);
            return bytes;
        }

        private static readonly byte[] PngPrefix = { 137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82 };
        private static void CheckPng(byte[] bytes)
        {
            Check(bytes.Length >= 24,"PNG 数据不完整。");
            for(int i=0; i<PngPrefix.Length; i++)
                Check(bytes[i] == PngPrefix[i],"附件不是 PNG 文件。");
            int width = bytes[16]<<24 | bytes[17]<<16 | bytes[18]<<8 | bytes[19];
            int height = bytes[20]<<24 | bytes[21]<<16 | bytes[22]<<8 | bytes[23];
            Check(width > 0 && width <= 32768 && height > 0 && height <= 32768 &&
                (long)width*height <= 64000000, "PNG 图片像素数异常。");
        }

        private static void CopyPhoto(ZipArchiveEntry member, Stream? output, Photo photo, byte[] buffer)
        {
            using var input = member.Open();
            using var sha = SHA256.Create();
            int read;
            long total = 0;
            var header = new byte[24];
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (total < header.Length)
                    Buffer.BlockCopy(buffer,0,header,(int)total,Math.Min(header.Length-(int)total,read));
                total += read;
                Check(total <= member.Length, "图片长度异常。");
                sha.TransformBlock(buffer, 0, read, buffer, 0);
                output?.Write(buffer, 0, read);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            Check(total == member.Length && Convert.ToBase64String(sha.Hash) == photo.Hash,
                "照片与清单不符，无法覆盖原文件。");
            CheckPng(header);
        }

        public static long StoredBytes(string path, Entry entry)
        {
            using var file = OpenFile(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            return entry.Photos.Where(p => p.Pending == null).Sum(p => Get(zip, p.Path, MaxPhotoBytes).Length);
        }

        public static void VerifyPhotos(string path, Entry entry)
        {
            using var file = OpenFile(path);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var buffer = new byte[65536];
            foreach (var photo in entry.Photos)
                CopyPhoto(Get(zip, photo.Path, MaxPhotoBytes), null, photo, buffer);
        }

        // Caller owns atomic replacement and the original file stream. Carry forward existing
        // PNGs in a bounded buffer, without decoding full-size images on each keystroke.
        public static void Write(Stream output, Entry entry, DateTimeOffset stamp, Stream? previous)
        {
            Check(entry.Photos.Count <= MaxPhotos, "一篇日记最多可放 60 张图片。");
            byte[] markdown = Utf8.GetBytes(entry.Text + ImageLinks(entry.Photos));
            Check(markdown.Length <= MaxMarkdown, "单篇 Markdown 正文不能超过 4 MiB。");
            string key = entry.Day.Key();
            var doc = new Manifest
            {
                title = key,
                date = key,
                filename = key + ".md",
                journal = new JournalInfo
                {
                    entryDate = key,
                    createdAt = (entry.CreatedAt ?? stamp).ToString("o", JournalDate.Invariant),
                    savedAt = stamp.ToString("o", JournalDate.Invariant),
                    markdownSha256 = Digest(markdown)
                }
            };

            using var source = previous == null ? null : new ZipArchive(previous, ZipArchiveMode.Read, true);
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, true, Utf8);
            using (var body = zip.CreateEntry("index.md", CompressionLevel.Optimal).Open())
                body.Write(markdown, 0, markdown.Length);

            long total = 0;
            var buffer = entry.Photos.Count == 0 ? Array.Empty<byte>() : new byte[65536];
            var ids = new HashSet<string>();
            foreach (var photo in entry.Photos)
            {
                Check(Guid.TryParseExact(photo.Id, "N", out Guid guid) && guid.ToString("N") == photo.Id &&
                    ids.Add(photo.Id), "照片编号无效。");
                var asset = new Asset { id = photo.Id, path = photo.Path, sha256 = photo.Hash,
                    alt = "照片 " + (doc.assets.Count + 1).ToString(JournalDate.Invariant) };
                doc.assets.Add(asset);
                // Already compressed. Level 0 uses stored DEFLATE blocks on .NET Framework.
                using var dest = zip.CreateEntry(asset.path, CompressionLevel.NoCompression).Open();
                if (photo.Pending != null)
                {
                    CheckPng(photo.Pending);
                    int len = photo.Pending.Length;
                    Check(len <= MaxPhotoBytes, "单张 PNG 不能超过 48 MiB。");
                    total += len;
                    Check(total <= MaxAllPhotos, "本篇照片超过 192 MiB，请移除部分照片。");
                    dest.Write(photo.Pending, 0, len);
                }
                else
                {
                    if (source == null) throw new ArchiveProblem("无法找到原日记里的照片。");
                    var member = Get(source, asset.path, MaxPhotoBytes);
                    total += member.Length;
                    Check(total <= MaxAllPhotos, "本篇照片超过 192 MiB，请移除部分照片。");
                    CopyPhoto(member, dest, photo, buffer);
                }
            }
            using var json = zip.CreateEntry("manifest.json", CompressionLevel.Optimal).Open();
            new DataContractJsonSerializer(typeof(Manifest)).WriteObject(json, doc);
        }
    }
}
