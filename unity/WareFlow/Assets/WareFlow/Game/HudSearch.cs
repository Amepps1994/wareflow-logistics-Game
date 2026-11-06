using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The top bar's search box (the original TopBar.tsx SearchBox and searchState): the sites, trucks, forklifts, people
    /// on site, the yard tractor, shipments, docks and pallets whose id or name holds what is typed, ten at most. The
    /// '/' key (Settings → Controls can move it) puts the cursor in it; the arrow keys move through the hits, Enter or a
    /// click picks one (selected and the camera to it; a shipment is tracked; an open site is gone to, another opens the
    /// network menu), Escape clears it.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>A hit: what it is (its icon), its title and the line under it, and the thing it stands for (none for a site).</summary>
        public sealed class SearchHit
        {
            public string key, icon, title, sub;
            public EntityRef @ref;
            public bool site;
        }

        VisualElement searchBox, searchDrop;
        TextField searchField;
        Label searchKbd;
        string searchQ = "";
        int searchActive;
        bool searchOpen;
        List<SearchHit> searchHits = new List<SearchHit>();
        string searchSig;
        float searchRefreshAt;
        /// <summary>The frame the key put the cursor in the box (its character must not land there), and the frame Escape left it.</summary>
        int searchFocusFrame = -10, searchEscFrame = -10;

        static string Lbl<TK>(Dictionary<TK, string> d, TK k) => d.TryGetValue(k, out var v) ? v : k.ToString();

        /// <summary>What matches the query, ten at most (the original's searchState, in its order).</summary>
        public static List<SearchHit> SearchState(GameState st, string q)
        {
            var o = new List<SearchHit>();
            string query = (q ?? "").Trim().ToLowerInvariant();
            if (query.Length == 0) return o;
            bool Has(params string[] xs)
            {
                foreach (var x in xs)
                    if (x != null && x.ToLowerInvariant().Contains(query)) return true;
                return false;
            }
            foreach (var site in Sites.SITES)
                if (Has(site.name, site.code, site.@short))
                    o.Add(new SearchHit { key = $"site:{site.id}", icon = "building-2", title = site.name, sub = $"{site.code} · {(site.id == st.siteId ? "you are here" : "site")}", site = true });
            foreach (var t in st.trucks.ValuesInPlace)
            {
                string c = Carriers.Carrier(t.carrierId).name;
                if (Has(t.id, c, t.driver, t.plate)) o.Add(new SearchHit { key = t.id, icon = "truck", title = t.id, sub = $"{c} · {Lbl(Describe.TRUCK_STATUS_LABEL, t.status)}", @ref = new EntityRef(EntityKind.truck, t.id) });
            }
            foreach (var f in st.forklifts.ValuesInPlace)
                if (Has(f.id, f.@operator)) o.Add(new SearchHit { key = f.id, icon = "forklift", title = f.id, sub = $"{f.@operator} · {Lbl(Describe.FORKLIFT_STATUS_LABEL, f.status)}", @ref = new EntityRef(EntityKind.forklift, f.id) });
            int people = 0;
            if (st.staff != null)
                foreach (var m in st.staff.ValuesInPlace)
                {
                    if (people >= 4) break;
                    if (m.status != StaffStatus.offsite && Has(m.name, m.id))
                    {
                        o.Add(new SearchHit { key = m.id, icon = "hard-hat", title = m.name, sub = $"{Lbl(Staff.ROLE_LABEL, m.role)} · {Lbl(StaffViews.STAFF_STATUS_LABEL, m.status)}", @ref = new EntityRef(EntityKind.staff, m.id) });
                        people++;
                    }
                }
            var yt = st.yard?.tractor;
            if (yt != null && Has(yt.id, "yard tractor", "terminal tractor", "shunter"))
                o.Add(new SearchHit { key = yt.id, icon = "tractor", title = yt.id, sub = $"Yard tractor · {Lbl(Describe.TRACTOR_STATUS_LABEL, yt.status)}", @ref = new EntityRef(EntityKind.tractor, yt.id) });
            foreach (var sh in st.shipments.ValuesInPlace)
                if (Has(sh.id, sh.customer, sh.destination, sh.origin))
                    o.Add(new SearchHit { key = sh.id, icon = "route", title = $"#{sh.id}", sub = $"{(sh.type == ShipmentType.inbound ? $"From {sh.origin}" : $"To {sh.destination}")} · {Lbl(Describe.SHIPMENT_STATUS_LABEL, sh.status)}", @ref = new EntityRef(EntityKind.shipment, sh.id) });
            foreach (var d in st.docks.ValuesInPlace)
                if (Has($"dock {d.number}", DockName(d).ToLowerInvariant(), d.id))
                    o.Add(new SearchHit { key = d.id, icon = "warehouse", title = DockName(d), sub = d.status.ToString(), @ref = new EntityRef(EntityKind.dock, d.id) });
            int pallets = 0;
            foreach (var p in st.pallets.ValuesInPlace)
            {
                if (pallets >= 6) break;
                Product pr;
                try
                {
                    pr = Products.Product(p.sku);
                }
                catch (System.InvalidOperationException)
                {
                    continue;
                }
                if (Has(p.id, p.sku, pr.name))
                {
                    o.Add(new SearchHit { key = p.id, icon = "package", title = p.id, sub = $"{pr.name} · {Js.S(p.recordedUnits)} units", @ref = new EntityRef(EntityKind.pallet, p.id) });
                    pallets++;
                }
            }
            if (o.Count > 10) o.RemoveRange(10, o.Count - 10);
            return o;
        }

        /// <summary>The text that shows the search field's words or its placeholder.</summary>
        TextElement TbSearchText;
        /// <summary>Whether the box was last painted empty (its placeholder in the quieter ink), or not yet painted.</summary>
        bool? TbSearchEmpty;
        /// <summary>Each hit's icon in the row's grey ink and in the blue of the row the arrow keys or the pointer are on.</summary>
        readonly List<(VisualElement off, VisualElement on)> TbSearchIcons = new List<(VisualElement, VisualElement)>();

        /// <summary>The box near the start of the top bar (after the brand): a magnifier, the field and the key that reaches it.</summary>
        void BuildSearchBox(VisualElement bar)
        {
            // TopBar.module.css .search: a 36 px box that takes the room up to 440 px; pale with a light line, white with a blue line while typing
            searchBox = Ui.Row(8);
            searchBox.name = "Search";
            searchBox.style.flexGrow = 1;
            searchBox.style.flexShrink = 1;
            searchBox.style.flexBasis = 360;
            searchBox.style.minWidth = 180;
            searchBox.style.maxWidth = 440;
            searchBox.style.height = 36;
            // the bar's 14 px gap and the box's own 18 px after the brand
            searchBox.style.marginLeft = 32;
            searchBox.style.marginRight = 14;
            Ui.Round(searchBox, Theme.RadiusMd);
            searchBox.style.paddingTop = 0;
            searchBox.style.paddingBottom = 0;
            searchBox.style.paddingLeft = 12;
            searchBox.style.paddingRight = 8;
            searchField = new TextField { name = "Search field" };
            Ui.Grow(searchField);
            searchField.style.marginLeft = 0;
            searchField.style.marginRight = 0;
            searchField.style.marginTop = 0;
            searchField.style.marginBottom = 0;
            searchField.style.fontSize = Theme.FsBody;
            Theme.Weight(searchField, 500);
            searchField.textEdition.placeholder = "Search trucks, forklifts, people, pallets…";
            searchField.textEdition.hidePlaceholderOnFocus = false;
            var input = searchField.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = StyleTb.Clear;
                Theme.Border(input, StyleTb.Clear, 0);
                input.style.paddingLeft = 0;
                input.style.paddingRight = 0;
                TbSearchText = input.Q<TextElement>();
            }
            StyleTb.FieldInk(searchField, input);
            // the frame: pale, white with a blue line while the field has the keys
            _ = new StyleTb.FieldFrame(searchBox, searchField, Theme.Ink50, Theme.Ink150, Theme.Paper, Theme.Blue300, Theme.Blue300);
            TbSearchPlaceholder();
            searchField.RegisterValueChangedCallback(e =>
            {
                string v = e.newValue ?? "";
                // the key that put the cursor here does not type itself into the box
                if (Time.frameCount - searchFocusFrame <= 2 && v == Keybinds.BoundKey("search", Keybinds.Current))
                {
                    searchField.SetValueWithoutNotify("");
                    v = "";
                }
                searchQ = v;
                searchActive = 0;
                searchOpen = true;
                SearchRefresh(true);
            });
            searchField.RegisterCallback<FocusInEvent>(_ =>
            {
                searchOpen = true;
                SearchRefresh(true);
            });
            searchField.RegisterCallback<KeyDownEvent>(SearchKey, TrickleDown.TrickleDown);
            // primitives' .kbd
            searchKbd = StyleTb.Kbd(Ui.T(Keybinds.Cap("search"), Theme.FsCaption, Theme.Ink600, false, false));
            Ui.Kids(searchBox, ToolIcon("search", 16, Theme.Ink400), searchField, searchKbd);
            searchBox.tooltip = $"Search sites, trucks, forklifts, people, pallets and shipments ({Keybinds.Cap("search")})";
            // after the brand, as in the original (at the start when there is none)
            int at = TbBrandBox != null && TbBrandBox.parent == bar ? bar.IndexOf(TbBrandBox) + 1 : 0;
            bar.Insert(at, searchBox);
        }

        /// <summary>The field's words in dark ink, its placeholder in the quieter ink (TopBar.module.css .searchInput::placeholder).</summary>
        void TbSearchPlaceholder()
        {
            if (searchField == null) return;
            bool empty = string.IsNullOrEmpty(searchField.value);
            if (TbSearchEmpty == empty) return;
            TbSearchEmpty = empty;
            if (TbSearchText != null) TbSearchText.style.color = empty ? Theme.Ink400 : Theme.Ink900;
        }

        /// <summary>The list of hits, hanging under the box over the panel.</summary>
        void BuildSearchDrop(VisualElement root)
        {
            // TopBar.module.css .dropdown: as wide as the box (SearchRefresh), white, a light line
            searchDrop = BarUi.Popover(420);
            searchDrop.name = "Search results";
            Ui.Pad(searchDrop, 6, 6);
            root.Add(searchDrop);
        }

        void SearchKey(KeyDownEvent e)
        {
            switch (e.keyCode)
            {
                case KeyCode.DownArrow:
                    searchActive = Mathf.Max(0, Mathf.Min(searchHits.Count - 1, searchActive + 1));
                    PaintSearchRows();
                    e.StopPropagation();
                    break;
                case KeyCode.UpArrow:
                    searchActive = Mathf.Max(0, searchActive - 1);
                    PaintSearchRows();
                    e.StopPropagation();
                    break;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    if (searchActive >= 0 && searchActive < searchHits.Count) SearchChoose(searchHits[searchActive]);
                    e.StopPropagation();
                    break;
                case KeyCode.Escape:
                    searchEscFrame = Time.frameCount;
                    SearchClear();
                    e.StopPropagation();
                    break;
            }
        }

        /// <summary>The search key: the cursor in the box.</summary>
        void FocusSearch()
        {
            if (searchField == null) return;
            searchFocusFrame = Time.frameCount;
            searchField.Focus();
            searchOpen = true;
            SearchRefresh(true);
        }

        void SearchClear()
        {
            searchQ = "";
            searchActive = 0;
            searchOpen = false;
            searchField?.SetValueWithoutNotify("");
            searchField?.Blur();
            SearchRefresh(true);
        }

        void SearchChoose(SearchHit r)
        {
            if (r == null || runner?.Net == null) return;
            if (r.site)
            {
                string id = r.key.Substring(5);
                var net = runner.Net;
                if (net.sites.ContainsKey(id) && id != net.activeId) BarGoToSite(id);
                else
                {
                    // the network menu: the site is here, can be opened, or is locked
                    topMenu = TopMenu.site;
                    topMenuDirty = true;
                }
            }
            else if (r.@ref != null)
            {
                // selected and the camera to it; a shipment becomes the tracked one (Select)
                Select(r.@ref);
            }
            SearchClear();
        }

        /// <summary>Every frame: the key on the box, a press elsewhere closing the list, the hits a couple of times a second.</summary>
        void UpdateSearch(GameState s)
        {
            if (searchBox == null) return;
            // (the field can be set without its change event: a picture's query, Escape clearing it)
            TbSearchPlaceholder();
            string cap = Keybinds.Cap("search");
            if (searchKbd.text != cap)
            {
                searchKbd.text = cap;
                searchBox.tooltip = $"Search sites, trucks, forklifts, people, pallets and shipments ({cap})";
            }
            if (runner.InTitle)
            {
                if (searchOpen || searchQ.Length > 0) SearchClear();
                return;
            }
            var mouse = Mouse.current;
            if (searchOpen && mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame))
            {
                var hit = BarPickAt(mouse.position.ReadValue());
                if (!BarUi.Inside(hit, searchBox) && !BarUi.Inside(hit, searchDrop)) searchOpen = false;
            }
            SearchRefresh(false, s);
        }

        void SearchRefresh(bool now, GameState s = null)
        {
            if (searchDrop == null) return;
            bool open = searchOpen && searchQ.Trim().Length > 0;
            BarUi.Show(searchDrop, open);
            if (!open)
            {
                searchSig = null;
                return;
            }
            if (!now && Time.unscaledTime < searchRefreshAt && searchSig != null) return;
            // never between a press and its release: the row pressed would be gone before its click
            var mouse = Mouse.current;
            if (!now && mouse != null && mouse.leftButton.isPressed && searchSig != null) return;
            searchRefreshAt = Time.unscaledTime + 0.5f;
            s ??= runner?.Net?.Active.state;
            if (s == null) return;
            searchHits = SearchState(s, searchQ);
            if (searchActive >= searchHits.Count) searchActive = Mathf.Max(0, searchHits.Count - 1);
            var at = searchBox.worldBound;
            if (!float.IsNaN(at.xMin)) searchDrop.style.left = at.xMin;
            if (!float.IsNaN(at.yMax)) searchDrop.style.top = at.yMax + 6;
            if (!float.IsNaN(at.width) && at.width > 0) searchDrop.style.width = at.width;
            var sig = new System.Text.StringBuilder(searchQ);
            foreach (var h in searchHits) sig.Append('|').Append(h.key).Append(':').Append(h.sub);
            string key = sig.ToString();
            if (key == searchSig)
            {
                PaintSearchRows();
                return;
            }
            searchSig = key;
            searchDrop.Clear();
            searchRows.Clear();
            TbSearchIcons.Clear();
            if (searchHits.Count == 0)
            {
                // .noResults
                var none = Ui.T($"Nothing matches “{searchQ}”.", Theme.FsMeta, Theme.Ink500);
                none.style.unityTextAlign = TextAnchor.MiddleCenter;
                Ui.Pad(none, 14, 10);
                searchDrop.Add(none);
                return;
            }
            for (int i = 0; i < searchHits.Count; i++)
            {
                var h = searchHits[i];
                int index = i;
                // .result: the icon in the row's grey ink (blue on the row picked), the title, then its line cut short
                var row = Ui.Row(10);
                Ui.Round(row, 8);
                Ui.Pad(row, 8, 10);
                var title = Ui.T(h.title, Theme.FsBody, Theme.Ink900, true, false);
                title.style.flexShrink = 0;
                title.pickingMode = PickingMode.Ignore;
                var sub = Ui.T(h.sub, Theme.FsMeta, Theme.Ink500, false, false);
                sub.style.overflow = Overflow.Hidden;
                sub.style.textOverflow = TextOverflow.Ellipsis;
                sub.pickingMode = PickingMode.Ignore;
                var icons = new VisualElement { pickingMode = PickingMode.Ignore };
                icons.style.width = 18;
                icons.style.flexShrink = 0;
                icons.style.alignItems = Align.Center;
                var iconOff = ToolIcon(h.icon, 16, Theme.Ink600);
                var iconOn = ToolIcon(h.icon, 16, Theme.Blue700);
                iconOn.style.display = DisplayStyle.None;
                icons.Add(iconOff);
                icons.Add(iconOn);
                TbSearchIcons.Add((iconOff, iconOn));
                Ui.Kids(row, icons, title, Ui.Grow(sub));
                row.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    searchActive = index;
                    PaintSearchRows();
                });
                row.RegisterCallback<ClickEvent>(_ => SearchChoose(h));
                searchDrop.Add(row);
                searchRows.Add(row);
            }
            PaintSearchRows();
        }

        readonly List<VisualElement> searchRows = new List<VisualElement>();

        /// <summary>The hit the arrow keys or the pointer are on, highlighted.</summary>
        void PaintSearchRows()
        {
            for (int i = 0; i < searchRows.Count; i++)
            {
                // TopBar.module.css .resultActive: the palest blue, the icon in blue
                bool on = i == searchActive;
                var want = on ? Theme.Blue50 : StyleTb.Clear;
                if (searchRows[i].style.backgroundColor != want) searchRows[i].style.backgroundColor = want;
                if (i < TbSearchIcons.Count)
                {
                    BarUi.Show(TbSearchIcons[i].off, !on);
                    BarUi.Show(TbSearchIcons[i].on, on);
                }
            }
        }
    }
}
