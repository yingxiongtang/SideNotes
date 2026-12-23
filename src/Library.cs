using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Xml;

namespace SideNotes
{
    [DataContract]
    public sealed class Snippet
    {
        private static readonly char[] LineBreaks = { '\r', '\n' };

        [DataMember(Name = "id", IsRequired = true)]
        public string Id { get; set; }

        [DataMember(Name = "title", IsRequired = true)]
        public string Title { get; set; }

        [DataMember(Name = "body", IsRequired = true)]
        public string Body { get; set; }

        [DataMember(Name = "command")]
        public bool IsCommand { get; set; }

        [DataMember(Name = "pinned", EmitDefaultValue = false)]
        public bool IsPinned { get; set; }

        [DataMember(Name = "copies", EmitDefaultValue = false)]
        internal int Copies { get; set; }

        internal Snippet Clone()
        {
            return (Snippet)MemberwiseClone();
        }

        public string Preview
        {
            get
            {
                string text = Body.TrimStart();
                int lineBreak = text.IndexOfAny(LineBreaks, 0, Math.Min(text.Length, 181));
                return lineBreak < 0 ? Ellipsize(text, 180) : text.Substring(0, lineBreak);
            }
        }

        internal static string TitleFrom(string body)
        {
            string firstLine = body.TrimStart();
            int lineBreak = firstLine.IndexOfAny(LineBreaks);
            if (lineBreak >= 0)
                firstLine = firstLine.Substring(0, lineBreak);
            return Ellipsize(firstLine.TrimEnd(), 64);
        }

        private static string Ellipsize(string text, int limit)
        {
            if (text.Length <= limit)
                return text;
            if (char.IsHighSurrogate(text[limit - 1]))
                limit--;
            return text.Substring(0, limit) + "…";
        }
    }

    internal enum DockPosition
    {
        Left,
        Right,
        Top
    }

    [DataContract]
    internal sealed class Library
    {
        [DataMember(Name = "version", IsRequired = true)]
        internal int Version = 1;

        [DataMember(Name = "items", IsRequired = true)]
        internal List<Snippet> Items = new List<Snippet>();

        [DataMember(Name = "dockLeft")]
        private bool dockLeft;

        // Deserializing an older file leaves this false, preserving its saved side.
        [DataMember(Name = "dockTop", EmitDefaultValue = false)]
        private bool dockTop = true;

        internal DockPosition Position
        {
            get
            {
                if (dockTop)
                    return DockPosition.Top;
                return dockLeft ? DockPosition.Left : DockPosition.Right;
            }
            set
            {
                dockTop = value == DockPosition.Top;
                dockLeft = value == DockPosition.Left;
            }
        }

        [DataMember(Name = "pinned")]
        internal bool Pinned;

        [DataMember(Name = "summary", EmitDefaultValue = false)]
        internal bool Summary;
    }

    internal sealed class LibraryStore
    {
        private readonly string directory;
        private readonly string primaryFile;
        private readonly string backupFile;
        private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(Library));
        private bool primaryValid;

        internal LibraryStore(string directory)
        {
            this.directory = directory;
            primaryFile = Path.Combine(directory, "library.json");
            backupFile = Path.Combine(directory, "library.json.bak");
        }

        internal Library Load(out bool recovered)
        {
            recovered = false;
            if (!File.Exists(primaryFile) && !File.Exists(backupFile))
                return new Library();

            Exception readError;
            Library primary = TryRead(primaryFile, out readError);
            if (primary != null)
            {
                if (primary.Version != 1)
                    throw new InvalidDataException("保存文件来自其他版本。请使用与它匹配的侧签版本。\n" + primaryFile);
                primaryValid = true;
                return primary;
            }

            if (File.Exists(backupFile))
            {
                Exception backupError;
                Library backup = TryRead(backupFile, out backupError);
                if (backup != null && backup.Version == 1)
                {
                    recovered = true;
                    return backup;
                }
            }

            throw new IOException("无法读取保存文件。请检查文件是否可访问。\n" + primaryFile, readError);
        }

        internal void Save(Library library, bool keepBackup = true)
        {
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    serializer.WriteObject(stream, library);
                    stream.Flush(true);
                }

                if (File.Exists(primaryFile))
                    File.Replace(temporary, primaryFile, primaryValid && keepBackup ? backupFile : null);
                else
                    File.Move(temporary, primaryFile);

                primaryValid = true;
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private Library TryRead(string path, out Exception failure)
        {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Library library = (Library)serializer.ReadObject(stream);
                    if (library == null)
                        throw new InvalidDataException("保存文件为空。");
                    if (library.Version == 1)
                    {
                        Validate(library);
                        int firstRegular = library.Items.FindIndex(item => !item.IsPinned);
                        if (firstRegular >= 0 && library.Items.FindIndex(firstRegular, item => item.IsPinned) >= 0)
                            library.Items = library.Items.OrderByDescending(item => item.IsPinned).ToList();
                    }
                    failure = null;
                    return library;
                }
            }
            catch (InvalidDataException exception) { failure = exception; }
            catch (IOException exception) { failure = exception; }
            catch (UnauthorizedAccessException exception) { failure = exception; }
            catch (SerializationException exception) { failure = exception; }
            catch (XmlException exception) { failure = exception; }
            return null;
        }

        private static void Validate(Library library)
        {
            if (library.Items == null)
                throw new InvalidDataException("保存文件缺少条目列表。");

            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (Snippet item in library.Items)
            {
                if (item == null || string.IsNullOrEmpty(item.Id) || !ids.Add(item.Id) ||
                    string.IsNullOrWhiteSpace(item.Title) || string.IsNullOrWhiteSpace(item.Body))
                    throw new InvalidDataException("保存文件包含无效条目。");
            }
        }
    }
}
