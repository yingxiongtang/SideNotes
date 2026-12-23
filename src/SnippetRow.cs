using System.ComponentModel;

namespace SideNotes
{
    internal sealed class SnippetRow : INotifyPropertyChanged
    {
        private bool editing;
        private bool draftIsCommand;

        internal SnippetRow(Snippet entry)
        {
            Entry = entry;
        }

        public Snippet Entry { get; private set; }
        public string DraftTitle { get; set; }
        public string DraftBody { get; set; }
        public bool Editing { get { return editing; } }

        public bool DraftIsCommand
        {
            get { return draftIsCommand; }
            set
            {
                if (draftIsCommand == value)
                    return;
                draftIsCommand = value;
                Notify("DraftIsCommand");
            }
        }

        internal bool HasDraft
        {
            get { return Editing && (DraftTitle != Entry.Title || DraftBody != Entry.Body || DraftIsCommand != Entry.IsCommand); }
        }

        internal void Begin()
        {
            DraftTitle = Entry.Title;
            DraftBody = Entry.Body;
            draftIsCommand = Entry.IsCommand;
            editing = true;
            Notify("Editing");
        }

        internal void End()
        {
            editing = false;
            Notify("Editing");
            DraftTitle = DraftBody = null;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Notify(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
