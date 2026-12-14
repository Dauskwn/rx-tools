using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

// 只为可见行和相邻行创建控件。事件绑定了下标，复用时要同时核对不可变条目。
internal sealed class CardViewport : Panel
{
    internal bool ListMode;
    internal string Group;
    readonly List<string> Recent;
    int Row { get { return ListMode ? 58 : 96; } }
    readonly CustomStore store;
    readonly VScrollBar scroll = new VScrollBar();
    readonly Dictionary<int, CustomPhraseCard> cards = new Dictionary<int, CustomPhraseCard>();
    readonly Label empty = new Label { AutoSize = true, UseMnemonic = false, Location = new Point(8, 20) };
    readonly List<int> matches = new List<int>();
    internal Func<int, CustomPhraseCard> CreateCard;
    internal List<CustomEntry> MatchingCards() { return matches.ConvertAll(i => store[i]); }

    internal CardViewport(CustomStore store, List<string> recent = null)
    {
        this.store = store;
        Recent = recent ?? new List<string>();
        DoubleBuffered = true;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        Controls.Add(empty);
        Controls.Add(scroll);
        scroll.SmallChange = Row;
        scroll.ValueChanged += delegate { RenderRows(); };
        Resize += delegate { UpdateRange(false); };
        VisibleChanged += delegate { if (Visible) UpdateRange(false); };
    }

    internal void Filter(string query, int category, bool resetScroll)
    {
        matches.Clear();
        scroll.SmallChange = Row;
        for (int i = 0; i < store.Count; i++)
        {
            CustomEntry entry = store[i];
            if (Group != null && Group != entry.Group) continue;
            if (category == 3 && !entry.Starred || category == 4 && !Recent.Contains(entry.Id)) continue;
            int kind;
            string src;
            bool image = CustomBody.ParseCustomBody(entry.Body, out kind, out src);
            if ((category == 1 && image) || (category == 2 && !image)) continue;
            if (query.Length == 0 || entry.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || entry.Group.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || (image ? src : entry.Body).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) matches.Add(i);
        }
        if (category == 4) matches.Sort(delegate(int a, int b) { return Recent.IndexOf(store[a].Id).CompareTo(Recent.IndexOf(store[b].Id)); });
        empty.Text = store.Count == 0 ? "点击「新建文本」或拖入图片，创建第一张卡片。"
            : category == 3 && query.Length == 0 ? "点击卡片右上角的星号，即可加入收藏。"
            : category == 4 && query.Length == 0 ? "本次运行还没有复制过这个分组的卡片。"
            : query.Length > 0 ? "没有匹配的卡片。按 Esc 清空搜索框。" : "这个分类还没有卡片。";
        empty.Visible = matches.Count == 0;
        UpdateRange(resetScroll);
    }

    int Columns { get { return ListMode ? 1 : Math.Max(1, (ClientSize.Width - scroll.Width) / 282); } }
    int MaxOffset { get { return Math.Max(0, scroll.Maximum - scroll.LargeChange + 1); } }
    bool updating;
    void UpdateRange(bool reset)
    {
        updating = true;
        try
        {
            int height = Math.Max(1, ClientSize.Height);
            int total = (matches.Count + Columns - 1) / Columns * Row;
            scroll.SetBounds(ClientSize.Width - scroll.Width, 0, scroll.Width, height);
            scroll.Visible = total > height;
            scroll.Maximum = Math.Max(0, total - 1);
            scroll.LargeChange = height;
            scroll.Value = reset ? 0 : Math.Min(scroll.Value, MaxOffset);
        }
        finally { updating = false; }
        RenderRows();
    }

    void RenderRows()
    {
        if (updating || !Visible || CreateCard == null || ClientSize.Width < 100) return;
        int cols = Columns, y = scroll.Value;
        int pitch = (ClientSize.Width - (scroll.Visible ? scroll.Width + 4 : 0) + 10) / cols;
        int start = Math.Max(0, y / Row - 1) * cols;
        int end = Math.Min(matches.Count, ((y + ClientSize.Height) / Row + 2) * cols);
        var keep = new HashSet<int>();
        for (int i = start; i < end; i++) keep.Add(matches[i]);
        SuspendLayout();
        try
        {
            foreach (int index in new List<int>(cards.Keys))
            {
                var old = cards[index];
                if (keep.Contains(index) && index < store.Count && old.Tag == store[index]) continue;
                cards.Remove(index);
                old.Dispose();
            }
            for (int i = start; i < end; i++)
            {
                int index = matches[i];
                if (index >= store.Count) continue;
                CustomPhraseCard card;
                bool add = !cards.TryGetValue(index, out card);
                if (add)
                {
                    card = CreateCard(index);
                    card.Tag = store[index];
                    card.TabStop = false;
                    cards[index] = card;
                }
                card.SetBounds(i % cols * pitch, i / cols * Row - y, pitch - 10, Row - (ListMode ? 4 : 10));
                if (add) Controls.Add(card);
            }
        }
        finally { ResumeLayout(false); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        scroll.Value = Math.Max(0, Math.Min(MaxOffset, scroll.Value - e.Delta * Row / 120));
        var handled = e as HandledMouseEventArgs;
        if (handled != null) handled.Handled = true;
    }
}
