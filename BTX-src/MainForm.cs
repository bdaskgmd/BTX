using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace BTX
{
    public class TileSlot
    {
        public List<string> Items = new List<string>();
        public int Active = 0;
        public string TileKind = "session"; // session or document
        public string Current
        {
            get { if (Items.Count == 0) return ""; Active = Math.Max(0, Math.Min(Active, Items.Count - 1)); return Items[Active]; }
            set { if (!Items.Contains(value)) { Items.Add(value); Active = Items.Count - 1; } else Active = Items.IndexOf(value); }
        }
    }

    public class GroupModel
    {
        public string SpaceId = "";
        public string Name = "组 1";
        public string Layout = "splitH"; // single, splitH, splitV, grid
        public int FocusedSlot = 0;
        public List<TileSlot> Slots = new List<TileSlot> { new TileSlot(), new TileSlot(), new TileSlot(), new TileSlot() };
        public TileSlot DocumentStack = null; // separate document-only Tile (never mixed with session tabs)

        public string GetIdAt(int i)
        {
            if (i < 0 || i >= Slots.Count) return "";
            return Slots[i].Current;
        }
    }

    public class PaletteEntry
    {
        public string Title = "";
        public string Sub = "";
        public string Icon = "file";
        public string Tag = "";
        public Action Act;
    }

    public partial class MainForm : Form
    {
        public Engine eng;
        private Timer uiTimer;
        private int tickCount = 0;
        private float pulse = 0f;
        private bool isClosing = false;

        // Navigation & layout state
        public string page = "sessions"; // chats, sessions, items, library, workspaces, members, automations, getstarted
        private Stack<string> navBack = new Stack<string>();
        private Stack<string> navForward = new Stack<string>();
        public bool listCollapsed = false;
        public float listWidth = 244;
        public float rightDockWidth = 304;
        public string rightDock = "bot"; // "none", "bot", "items", "overview", "pages"
        public bool showStart = false;
        public bool showMetro = false;
        public string charmsMode = "";
        public bool showPalette = false;
        public bool showTurnIsland = false;
        public bool showNotifications = false;
        public bool showCalendar = false;
        public string modal = "";

        // Selection states
        public string selectedChannelId = "c0";
        public string chatFilterTab = "全部";
        public string itemFilter = "全部";
        public string selectedWorkItemId = "w2";
        public bool itemsByGoal = true;
        public string libraryKindFilter = "全部";
        public int libraryView = 0; // 0 Metro tiles, 1 Win7 details
        public string wsTab = "files"; // files, git, commits
        public string selectedGitPath = "src/auth/session.ts";
        public string membersTab = "assistants"; // assistants, market, new
        public string marketTab = "teams"; // teams, single
        public string autoFilter = "全部";

        // Groups & document stack
        public List<GroupModel> groups = new List<GroupModel>();
        public int activeGroup = 0;
        public List<string> docTabIds = new List<string>();
        public int docTabIndex = 0;
        public bool docPanelOpen = false;
        public float docPanelWidth = 356;

        // Get Started / New Assistant / Modal form state
        public string formName = "";
        public string formJob = "";
        public string formAgent = "Claude Code";
        public string formModel = "Claude Opus 4.8";
        public string formEffort = "high";
        public string formWorkspace = "Default-Workspace";
        public string formPrompt = "";
        public string formSchedule = "每天 09:00";
        public string formCredit = "本机账号";
        public string installProgressAgent = "";
        public float installProgress = 0f;
        public bool focusPaletteOnShow = false;

        // Menus, toast, tooltips, hover
        public List<MenuOption> menuItems = null;
        public RectangleF menuRect;
        private float menuScroll = 0f;
        private string menuTitle = "";
        public Point mousePos = new Point(-100, -100);
        private string hoverTip = "";
        private int hoverTipSince = 0;
        private string lastHoverKey = "";
        public string toastText = "";
        private int toastUntil = 0;

        // Lattice 动效：页面切换入场（网格骨架解构）、弹窗入场；截图时可用 debugDeconstructOverride 固定进度
        public int pageEnterTick = 0;
        public float debugDeconstructOverride = -1f;
        public int modalEnterTick = 0;
        private string modalAnimSeen = "";
        public RectangleF lastHeroCard0Rect = RectangleF.Empty;

        // Scroll positions (bottom-anchored for chats/transcripts)
        public float listScroll = 0f, listScrollMax = 0f;
        public float chatScrollBottom = 99999f, dockChatScrollBottom = 0f, transcriptScrollBottom = 0f;
        public Dictionary<string, float> tileScrollBottom = new Dictionary<string, float>();
        public float pageScroll = 0f, pageScrollMax = 0f, docScroll = 0f, gitDiffScroll = 0f;

        // Native input boxes
        private TextBox[] promptBoxes = new TextBox[4];
        private TextBox chatBox, dockChatBox, filterBox, commitBox;
        private TextBox[] modalBoxes = new TextBox[6];
        private Dictionary<TextBox, string> cueCache = new Dictionary<TextBox, string>();
        private RectangleF[] promptBoxRects = new RectangleF[4];
        private bool[] promptBoxVisible = new bool[4];
        private RectangleF[] promptBoxBarRects = new RectangleF[4];
        private RectangleF chatBoxRect, dockChatBoxRect, filterBoxRect, commitBoxRect;
        private bool chatBoxShow, dockChatBoxShow, filterBoxShow, commitBoxShow;
        private RectangleF[] modalBoxRects = new RectangleF[6];
        private bool[] modalBoxShow = new bool[6];
        private string[] modalBoxCues = new string[6];
        private bool[] modalBoxMulti = new bool[6];
        private bool[] modalBoxSecret = new bool[6]; // 密码遮罩（API Key 等敏感输入框）
        // AI 大脑面板（Agents Hub 第 4 个 tab）状态
        private bool aiTabTestPending = false;
        private string aiTabTestResult = "";
        private int aiTabTestState = 0; // 0 未测试 / 1 成功 / 2 失败

        // Splitter drag
        private bool draggingListSplit = false, draggingRightSplit = false;
        private Point dragStartPt;
        private float dragStartVal;

        // Cached rects for custom chrome
        private RectangleF titleBarRect, minRect, maxRect, closeRect, backRect, fwdRect, refreshRect, topSearchRect, addrBarRect;
        private RectangleF startOrbRect, metroTaskBtnRect;
        private RectangleF turnIslandRect = RectangleF.Empty;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        private const int EM_SETCUEBANNER = 0x1501;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public MainForm()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Width = Math.Min(1600, wa.Width - 40);
            Height = Math.Min(980, wa.Height - 36);
            Left = wa.Left + (wa.Width - Width) / 2;
            Top = wa.Top + (wa.Height - Height) / 2 - 6;
            MinimumSize = new Size(1180, 740);
            KeyPreview = true;
            BackColor = Theme.Felt;
            Text = "BTX — 第一代 · 多智能体协作工作台";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { Icon = SystemIcons.Application; }

            eng = new Engine();
            eng.Changed += () => { if (!IsDisposed && !isClosing) BeginInvoke(new Action(() => { if (!IsDisposed) Invalidate(); })); };

            // Restore saved theme preference
            LoadUiPrefs();

            // 按当前空间加载隔离的 Group 布局（跨空间不串台）
            listWidth = 286;
            SyncGroupsWithSpace(eng.State.CurrentSpaceId);
            eng.ToastRequested += msg => { try { BeginInvoke((Action)(() => Toast(msg))); } catch { } };
            eng.SessionFocusRequested += ss => { try { BeginInvoke((Action)(() => { if (ss != null && ss.SpaceId == eng.State.CurrentSpaceId) { SwitchSpaceHost(eng.GetCurrentSpace()); SelectSessionInStage(ss.Id); } })); } catch { } };
            eng.FocusedSessionIdProvider = () => CurGroup != null ? CurGroup.GetIdAt(CurGroup.FocusedSlot) : "";

            InitInputs();

            uiTimer = new Timer { Interval = 120 };
            uiTimer.Tick += (s, e) =>
            {
                if (isClosing) return;
                tickCount++;
                pulse += 0.16f;
                if (tickCount % 3 == 0) eng.Tick();
                if (undoToastAction != null && Environment.TickCount > toastUntil) undoToastAction = null;
                if (showPalette && focusPaletteOnShow && !modalBoxes[0].Focused)
                {
                    focusPaletteOnShow = false;
                    modalBoxes[0].Focus();
                }
                Invalidate();
            };
            uiTimer.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try { int v = 2; DwmSetWindowAttribute(Handle, 33, ref v, 4); } catch { } // rounded corners on Win11 (ignored elsewhere)
            Invalidate();
        }

        private void LoadUiPrefs()
        {
            try
            {
                string p = System.IO.Path.Combine(eng.DataDir, "ui.cfg");
                if (System.IO.File.Exists(p))
                {
                    string[] lines = System.IO.File.ReadAllLines(p);
                    foreach (string l in lines)
                    {
                        if (l.StartsWith("skin=")) Theme.Skin = (SkinMode)int.Parse(l.Substring(5));
                        if (l.StartsWith("accent=")) { int a = int.Parse(l.Substring(7)); Theme.Accent = Color.FromArgb(a); }
                    }
                }
            }
            catch { }
        }

        public void SaveUiPrefs()
        {
            try
            {
                System.IO.File.WriteAllLines(System.IO.Path.Combine(eng.DataDir, "ui.cfg"), new[] { "skin=" + (int)Theme.Skin, "accent=" + Theme.Accent.ToArgb() });
            }
            catch { }
        }

        private TextBox MakeBox(string cue, Font font)
        {
            TextBox b = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(23, 25, 29),
                Font = font,
                Parent = this
            };
            cueCache[b] = "";
            b.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { CloseTransient(); e.Handled = true; e.SuppressKeyPress = true; }
            };
            Controls.Add(b);
            b.Visible = false;
            return b;
        }

        private void InitInputs()
        {
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                promptBoxes[i] = MakeBox("", Theme.F(9.5f)); promptBoxes[i].Multiline = true; promptBoxes[i].AcceptsReturn = true;
                promptBoxes[i].KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Return && !e.Shift)
                    {
                        e.SuppressKeyPress = true; e.Handled = true;
                        string id = Convert.ToString(promptBoxes[idx].Tag);
                        string txt = promptBoxes[idx].Text;
                        promptBoxes[idx].Clear();
                        SubmitTileInput(id, txt);
                    }
                };
            }
            chatBox = MakeBox("", Theme.F(9.5f)); chatBox.Multiline = true; chatBox.AcceptsReturn = true;
            chatBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Return && !e.Shift) { e.SuppressKeyPress = true; e.Handled = true; string t = chatBox.Text; if (string.IsNullOrWhiteSpace(t)) return; chatBox.Clear(); eng.SendChat(CurrentMainChannel(), t); chatScrollBottom = 0; }
            };
            dockChatBox = MakeBox("", Theme.F(9.5f)); dockChatBox.Multiline = true; dockChatBox.AcceptsReturn = true;
            dockChatBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Return && !e.Shift) { e.SuppressKeyPress = true; e.Handled = true; string t = dockChatBox.Text; if (string.IsNullOrWhiteSpace(t)) return; dockChatBox.Clear(); Channel targetCh = CurrentBotChannel(); if (targetCh != null) eng.SendChat(targetCh, t); dockChatScrollBottom = 0; chatScrollBottom = 0; }
            };
            filterBox = MakeBox("", Theme.F(9f));
            filterBox.TextChanged += (s, e) => Invalidate();
            commitBox = MakeBox("", Theme.F(9f));
            for (int i = 0; i < 6; i++)
            {
                modalBoxes[i] = MakeBox("", Theme.F(9.5f));
                modalBoxes[i].KeyDown += ModalBox_KeyDown;
            }
        }

        private void ModalBox_KeyDown(object sender, KeyEventArgs e)
        {
            int idx = Array.IndexOf(modalBoxes, (TextBox)sender);
            if (e.KeyCode == Keys.Escape) { CloseTransient(); e.Handled = true; e.SuppressKeyPress = true; return; }
            if (showPalette)
            {
                PaletteEntry sel = GetFilteredPalette().Skip(paletteIndex).FirstOrDefault();
                if (e.KeyCode == Keys.Down) { paletteIndex = Math.Min(GetFilteredPalette().Count - 1, paletteIndex + 1); Invalidate(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Up) { paletteIndex = Math.Max(0, paletteIndex - 1); Invalidate(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Return)
                {
                    List<PaletteEntry> list = GetFilteredPalette();
                    if (list.Count > 0) { PaletteEntry item = list[Math.Max(0, Math.Min(paletteIndex, list.Count - 1))]; CloseTransient(); item.Act?.Invoke(); }
                    e.SuppressKeyPress = true;
                }
            }
            else if (e.KeyCode == Keys.Return && !modalBoxMulti[Math.Max(0, idx)])
            {
                e.SuppressKeyPress = true;
                SubmitModalDefault();
            }
        }

        public int paletteIndex = 0;

        private void SetCue(TextBox b, string cue)
        {
            if (cue == null) cue = "";
            string prevCue;
            if (!cueCache.TryGetValue(b, out prevCue) || prevCue != cue)
            {
                cueCache[b] = cue;
                try { SendMessage(b.Handle, EM_SETCUEBANNER, (IntPtr)1, cue); } catch { }
            }
        }

        public bool SuppressMouseInputForCapture = false;

        public bool UiOverlayActive()
        {
            return modal != "" || menuItems != null || showStart || showPalette || charmsMode != "" || showTurnIsland || showNotifications || showCalendar || showMetro;
        }

        private void PlaceBox(TextBox b, RectangleF r, bool show, string cue, bool multiline = false)
        {
            if (!show || UiOverlayActive() || r.Width < 20 || r.Height < 10)
            {
                if (b.Visible) b.Visible = false;
                if (b.Focused) { try { ActiveControl = null; } catch { } }
                return;
            }
            r = Rectangle.Round(r);
            if (b.Left != (int)r.X || b.Top != (int)r.Y || b.Width != (int)r.Width || b.Height != (int)r.Height)
                b.SetBounds((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
            b.Multiline = multiline;
            b.AcceptsReturn = multiline;
            b.BackColor = Theme.InputBg;
            b.ForeColor = Theme.Ink;
            SetCue(b, cue);
            if (!b.Visible) b.Visible = true;
        }

        private void ResetBoxVisibilityFlags()
        {
            for (int i = 0; i < 4; i++) promptBoxVisible[i] = false;
            chatBoxShow = dockChatBoxShow = filterBoxShow = commitBoxShow = false;
            for (int i = 0; i < 6; i++) { modalBoxShow[i] = false; modalBoxMulti[i] = false; modalBoxSecret[i] = false; }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            isClosing = true;
            try { eng.KillAllTerminals(); eng.Save(); SaveUiPrefs(); } catch { }
            base.OnFormClosing(e);
        }

        // ---------------- Native chrome (drag / snap / resize) ----------------
        protected override void WndProc(ref Message m)
        {
            const int WM_NCCALCSIZE = 0x0083, WM_NCHITTEST = 0x0084, WM_GETMINMAXINFO = 0x0024;
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
            if (m.Msg == WM_GETMINMAXINFO)
            {
                base.WndProc(ref m);
                try
                {
                    MINMAXINFO mm = (MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(MINMAXINFO));
                    Rectangle wa = Screen.FromHandle(Handle).WorkingArea;
                    mm.ptMaxPosition.X = wa.Left; mm.ptMaxPosition.Y = wa.Top;
                    mm.ptMaxSize.X = wa.Width; mm.ptMaxSize.Y = wa.Height;
                    mm.ptMinTrackSize.X = 1180; mm.ptMinTrackSize.Y = 740;
                    Marshal.StructureToPtr(mm, m.LParam, true);
                }
                catch { }
                return;
            }
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result == 1) // HTCLIENT
                {
                    int x = (short)((long)m.LParam & 0xFFFF), y = (short)(((long)m.LParam >> 16) & 0xFFFF);
                    Point pt = PointToClient(new Point(x, y));
                    if (minRect.Contains(pt) || maxRect.Contains(pt) || closeRect.Contains(pt) || backRect.Contains(pt) || fwdRect.Contains(pt) || refreshRect.Contains(pt) || topSearchRect.Contains(pt) || addrBarRect.Contains(pt) || turnIslandRect.Contains(pt))
                        return;
                    if (WindowState != FormWindowState.Maximized)
                    {
                        bool l = pt.X <= 6, r = pt.X >= Width - 6, t = pt.Y <= 6, b = pt.Y >= Height - 6;
                        if (t && l) { m.Result = (IntPtr)13; return; } if (t && r) { m.Result = (IntPtr)14; return; }
                        if (b && l) { m.Result = (IntPtr)16; return; } if (b && r) { m.Result = (IntPtr)17; return; }
                        if (l) { m.Result = (IntPtr)10; return; } if (r) { m.Result = (IntPtr)11; return; }
                        if (t) { m.Result = (IntPtr)12; return; } if (b) { m.Result = (IntPtr)15; return; }
                    }
                    if (pt.Y < 34) { m.Result = (IntPtr)2; return; } // HTCAPTION
                }
                return;
            }
            base.WndProc(ref m);
        }

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }

        // ---------------- Keyboard shortcuts ----------------
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // 1. Ctrl+C/V/X/A/Z/Y/Insert 永远交给原生 TextBox 编辑，绝不劫持（修复旧版 Ctrl+C 被 Charms 占用问题）
            if (ShortcutCatalog.IsReservedEditingChord(keyData))
                return base.ProcessCmdKey(ref msg, keyData);

            // 模态打开时只响应 Esc 关闭，其他快捷键不穿透到后台
            if (modal != "")
            {
                if (keyData == Keys.Escape) { CloseTransient(); return true; }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            if (keyData == Keys.F1 || keyData == Keys.Apps)
            {
                if (keyData == Keys.F1) { modal = "shortcutHelp"; Invalidate(); }
                else { charmsMode = charmsMode == "" ? "settings" : ""; Invalidate(); }
                return true;
            }

            ShortcutEntry se = ShortcutCatalog.Match(keyData);
            if (se == null)
            {
                if (keyData == Keys.Escape) { CloseTransient(); return true; }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            switch (se.ActionId)
            {
                case "palette": TogglePalette(); break;
                case "toggleList": listCollapsed = !listCollapsed; SaveUiPrefs(); Invalidate(); break;
                case "settings": modal = "settings"; Invalidate(); break;
                case "shortcuts": modal = "shortcutHelp"; Invalidate(); break;
                case "newSessionTab":
                {
                    Session ns = eng.CreateSession("New session", "Claude Code", "sonnet", SeedData.DefaultWorkspacePath(), "", false, "", "", "", false);
                    ns.RuntimeMode = "本机 CLI";
                    ns.CreditSource = eng.GetCurrentSpace().DefaultCreditSource ?? "Agent/Model 账号";
                    SelectSessionInStage(ns.Id);
                    break;
                }
                case "openWorkspacePanel":
                {
                    Session fs = SessionAtSlot(CurGroup.FocusedSlot);
                    string dir = fs != null && Directory.Exists(fs.WorkspacePath) ? fs.WorkspacePath : (Directory.Exists(eng.ActiveFolder) ? eng.ActiveFolder : SeedData.DefaultWorkspacePath());
                    eng.LoadFolder(dir);
                    eng.RunGitStatusReadOnly();
                    Navigate("workspaces");
                    break;
                }
                case "newSessionModal": OpenNewSessionModal(); break;
                case "nextGroup": if (groups.Count > 0) activeGroup = (activeGroup + 1) % groups.Count; Invalidate(); break;
                case "gotoChats": TryOpenChatRespectingRules("page"); break;
                case "gotoSessions": Navigate("sessions"); break;
                case "gotoItems": Navigate("items"); break;
                case "focusSlot0": FocusSlot(0); break;
                case "focusSlot1": FocusSlot(1); break;
                case "focusSlot2": FocusSlot(2); break;
                case "focusSlot3": FocusSlot(3); break;
                case "toggleInterface": SwitchInterface(eng.State.InterfaceMode == "Classic" ? "New" : "Classic"); break;
                case "charms": charmsMode = charmsMode == "" ? "settings" : ""; CloseOtherPopups(); Invalidate(); break;
                case "metroStart": showMetro = !showMetro; CloseTransient(false); Invalidate(); break;
                case "closeTransient": CloseTransient(); break;
                default: return base.ProcessCmdKey(ref msg, keyData);
            }
            Invalidate();
            return true;
        }

        private bool AnyInputFocused()
        {
            Control a = ActiveControl;
            return a is TextBox;
        }

        private void FocusSlot(int idx)
        {
            GroupModel g = groups[activeGroup];
            int real = LayoutSlotCount(g.Layout) == 2 ? Math.Min(1, idx) : Math.Min(3, idx);
            g.FocusedSlot = real; page = "sessions"; CloseTransient(); Invalidate();
        }

        // ---------------- Mouse routing ----------------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (SuppressMouseInputForCapture) return;
            base.OnMouseMove(e);
            mousePos = e.Location;
            if (draggingListSplit)
            {
                listWidth = Math.Max(190, Math.Min(380, dragStartVal + (e.X - dragStartPt.X)));
                Invalidate(); return;
            }
            if (draggingRightSplit)
            {
                rightDockWidth = Math.Max(250, Math.Min(430, dragStartVal - (e.X - dragStartPt.X)));
                Invalidate(); return;
            }

            Cursor cur = Cursors.Default;
            if (CloseRectsHovered()) cur = Cursors.Hand;
            else if (!listCollapsed && Math.Abs(e.X - ListRightEdge) < 4 && e.Y > 72 && e.Y < Height - 44) cur = Cursors.SizeWE;
            else if (rightDock != "none" && Math.Abs(e.X - RightDockLeftEdge) < 4 && e.Y > 72 && e.Y < Height - 44) cur = Cursors.SizeWE;
            else if (IsOverInteractive(e.Location)) cur = Cursors.Hand;

            // Tooltip tracking
            string tipKey = CurrentHoverTip(e.Location);
            if (tipKey != lastHoverKey) { lastHoverKey = tipKey; hoverTip = tipKey; hoverTipSince = Environment.TickCount; }
            if (Cursor != cur) Cursor = cur;
        }

        private bool IsOverInteractive(Point p)
        {
            for (int i = hitRegions.Count - 1; i >= 0; i--)
            {
                HitRegion h = hitRegions[i];
                if (h.Enabled && h.Rect.Contains(p)) return h.Click != null || h.RightClick != null;
            }
            return false;
        }

        private string CurrentHoverTip(Point p)
        {
            if (menuItems != null || modal != "") return "";
            for (int i = hitRegions.Count - 1; i >= 0; i--)
            {
                HitRegion h = hitRegions[i];
                if (h.Rect.Contains(p) && !string.IsNullOrEmpty(h.Tip)) return h.Tip;
            }
            return "";
        }

        private float ListRightEdge => eng.State.InterfaceMode == "Classic" ? (listCollapsed ? 0 : Math.Max(230, Math.Min(380, listWidth))) : (listCollapsed ? 58 : 58 + listWidth);
        private float RightDockLeftEdge => rightDock == "none" ? Width - 50 : Width - 50 - rightDockWidth;

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (SuppressMouseInputForCapture) return; // 截图模式：保留注入的悬停坐标，避免 WM_MOUSELEAVE 清掉浮动介绍
            mousePos = new Point(-100, -100);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (SuppressMouseInputForCapture) return;
            base.OnMouseDown(e);
            mousePos = e.Location;
            if (e.Button == MouseButtons.Left)
            {
                if (!listCollapsed && Math.Abs(e.X - ListRightEdge) < 4 && e.Y > 72 && e.Y < Height - 44) { draggingListSplit = true; dragStartPt = e.Location; dragStartVal = listWidth; return; }
                if (rightDock != "none" && Math.Abs(e.X - RightDockLeftEdge) < 4 && e.Y > 72 && e.Y < Height - 44) { draggingRightSplit = true; dragStartPt = e.Location; dragStartVal = rightDockWidth; return; }
            }

            // Topmost overlays first
            if (menuItems != null)
            {
                HandleMenuMouse(e);
                return;
            }
            if (modal != "")
            {
                HandleModalMouse(e);
                return;
            }
            if (HandleOverlayMouse(e)) return;

            if (e.Button == MouseButtons.Right)
            {
                for (int i = hitRegions.Count - 1; i >= 0; i--)
                {
                    HitRegion h = hitRegions[i];
                    if (h.Enabled && h.RightClick != null && h.Rect.Contains(e.Location)) { h.RightClick(); Invalidate(); return; }
                }
                return;
            }

            for (int i = hitRegions.Count - 1; i >= 0; i--)
            {
                HitRegion h = hitRegions[i];
                if (h.Enabled && h.Click != null && h.Rect.Contains(e.Location))
                {
                    if (h.CloseMenusOnClick) CloseTransientMenusOnly();
                    h.Click();
                    Invalidate();
                    return;
                }
            }

            // Clicking backdrop in turn island / palette closes it
            if (showTurnIsland || showPalette || showNotifications || showCalendar) CloseTransient();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (SuppressMouseInputForCapture) { draggingListSplit = draggingRightSplit = false; return; }
            base.OnMouseUp(e);
            draggingListSplit = draggingRightSplit = false;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (menuItems != null) { menuScroll = Math.Max(0, menuScroll - e.Delta / 3); return; }
            if (showPalette) { paletteIndex = Math.Max(0, paletteIndex - Math.Sign(e.Delta)); return; }
            if (modal != "") { pageScroll = Math.Max(0, pageScroll - e.Delta / 3); return; }
            if (showMetro) { pageScroll = Math.Max(0, pageScroll - e.Delta / 4); return; }

            Point p = e.Location;
            if (p.Y >= Height - 44) return;
            if (!listCollapsed && p.X >= 0 && p.X < ListRightEdge && !(eng.State.InterfaceMode == "New" && p.X < 58))
            {
                listScroll = Math.Max(0, Math.Min(listScrollMax, listScroll - e.Delta * 0.5f)); Invalidate(); return;
            }
            float railLeft = eng.State.InterfaceMode == "Classic" ? Width - 48 : Width - 50;
            if (rightDock != "none" && p.X > RightDockLeftEdge && p.X < railLeft)
            {
                if (rightDock == "bot" && botDockTab == 0) chatScrollBottom = Math.Max(0, chatScrollBottom + e.Delta * 0.8f);
                else pageScroll = Math.Max(0, pageScroll - e.Delta / 3);
                Invalidate(); return;
            }
            RectangleF stageDocR = ComputeStageDocRect(lastCenterRect);
            if (!stageDocR.IsEmpty && stageDocR.Contains(p))
            {
                docScroll = Math.Max(0, docScroll - e.Delta / 3); Invalidate(); return;
            }
            // Center area
            if (page == "sessions")
            {
                // Find which slot hovered by rect
                for (int i = 0; i < 4; i++)
                {
                    if (SlotRect(i, out RectangleF sr) && sr.Contains(p))
                    {
                        string key = GetSlotScrollKey(i);
                        float cur = tileScrollBottom.TryGetValue(key, out float v) ? v : 0f;
                        tileScrollBottom[key] = Math.Max(0, cur + e.Delta * 0.8f);
                        Invalidate(); return;
                    }
                }
            }
            else if (page == "chats")
            {
                chatScrollBottom = Math.Max(0, chatScrollBottom + e.Delta * 0.8f); Invalidate(); return;
            }
            pageScroll = Math.Max(0, pageScroll - e.Delta / 3); Invalidate();
        }

        private float DocPanelLeft => RightDockLeftEdge - (docPanelOpen ? docPanelWidth : 0);

        private void CloseTransientMenusOnly()
        {
            menuItems = null;
        }

        public void CloseTransient(bool closeMetroToo = true)
        {
            menuItems = null; showStart = false; charmsMode = "";
            showTurnIsland = false; showPalette = false; showNotifications = false; showCalendar = false;
            modal = "";
            if (closeMetroToo) showMetro = false;
            foreach (TextBox b in modalBoxes) b.Visible = false;
        }

        private void CloseTransient() { CloseTransient(true); }

        public void Toast(string msg)
        {
            toastText = msg;
            toastUntil = Environment.TickCount + 3600;
            Invalidate();
        }

        public void Navigate(string newPage)
        {
            if (page != newPage)
            {
                navBack.Push(page); navForward.Clear();
            }
            page = newPage;
            pageEnterTick = Environment.TickCount;
            listScroll = 0; pageScroll = 0;
            showMetro = false; showStart = false; charmsMode = ""; showPalette = false; menuItems = null;
            if (newPage == "members" && membersTab == "new") { formName = ""; formJob = ""; }
            Invalidate();
        }

        private void GoBack()
        {
            if (navBack.Count == 0) { Toast("没有更早的访问记录"); return; }
            navForward.Push(page); page = navBack.Pop(); pageEnterTick = Environment.TickCount; CloseTransient(); Invalidate();
        }

        private void GoForward()
        {
            if (navForward.Count == 0) { Toast("没有更晚的访问记录"); return; }
            navBack.Push(page); page = navForward.Pop(); pageEnterTick = Environment.TickCount; CloseTransient(); Invalidate();
        }

        public void TogglePalette()
        {
            showPalette = !showPalette;
            showStart = false; menuItems = null; charmsMode = "";
            if (showPalette)
            {
                paletteIndex = 0; modalBoxes[0].Clear();
                modalBoxes[0].Visible = true; modalBoxes[0].Focus(); focusPaletteOnShow = true;
            }
            else modalBoxes[0].Visible = false;
            Invalidate();
        }

        public Channel CurrentMainChannel()
        {
            Channel ch = eng.State.Channels.FirstOrDefault(c => c.Id == selectedChannelId);
            return ch ?? eng.State.Channels[0];
        }

        public GroupModel CurGroup => groups[Math.Max(0, Math.Min(groups.Count - 1, activeGroup))];

        public int LayoutSlotCount(string layout) => layout == "single" ? 1 : (layout == "grid" ? 4 : 2);

        // ---------------- Paint pipeline ----------------
        public RectangleF lastCenterRect;
        private List<HitRegion> hitRegions = new List<HitRegion>();
        private RectangleF[] slotRects = new RectangleF[4];

        public bool Hov(RectangleF r) => menuItems == null && modal == "" && r.Contains(mousePos);

        private void RegHit(RectangleF r, string id, Action click, string tip = "", Action rightClick = null, bool closeMenus = true)
        {
            hitRegions.Add(new HitRegion { Rect = r, Id = id, Click = click, Tip = tip, RightClick = rightClick, CloseMenusOnClick = closeMenus });
        }

        private void RegBtn(Graphics g, RectangleF r, string text, string variant, Action click, string tip = "", Color? customColor = null, Font font = null)
        {
            bool h = Hov(r) || (menuItems != null && menuRect.Contains(mousePos) && menuRect.IntersectsWith(r) && r.Contains(mousePos));
            Gfx.Button(g, r, text, font ?? Theme.F(9f), variant, Hov(r), false, true, customColor);
            RegHit(r, "btn:" + (text + tip + r.X.ToString("0")), click, tip);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            try { OnPaintSafe(e); }
            catch (Exception exPaint)
            {
                try
                {
                    string dbgLog = Path.Combine(Path.GetTempPath(), "btx-paint-error.log");
                    File.AppendAllText(dbgLog, DateTime.Now.ToString("HH:mm:ss.fff") + " page=" + page + " space=" + (eng != null ? eng.State.CurrentSpaceId : "") + " mode=" + (eng != null ? eng.State.InterfaceMode : "") + " skin=" + Theme.Skin + "\r\n" + exPaint + "\r\n\r\n", Encoding.UTF8);
                }
                catch { }
            }
        }

        private void OnPaintSafe(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            // Always paint the ENTIRE client surface so partial dirty-rect frames can never leave stale pixels
            g.ResetTransform();
            g.SetClip(new RectangleF(0, 0, Width, Height), System.Drawing.Drawing2D.CombineMode.Replace);
            Gfx.Smooth(g);
            hitRegions.Clear();
            pendingIntro = null;
            ResetBoxVisibilityFlags();
            ResetShellBoxFlags();

            RectangleF bodyRect = new RectangleF(1, 72, Width - 2, Height - 72 - 44);
            DrawTitleBar(g);
            DrawToolAddressBar(g);

            // Fill body background
            using (SolidBrush bb = new SolidBrush(Theme.Felt)) g.FillRectangle(bb, bodyRect);

            DrawShellBody(g, bodyRect);
            g.ResetTransform();
            g.SetClip(new RectangleF(0, 0, Width, Height), System.Drawing.Drawing2D.CombineMode.Replace);
            DrawTaskbar(g, new RectangleF(0, Height - 44, Width, 44));

            // Sync native textboxes
            for (int i = 0; i < 4; i++)
            {
                bool vis = promptBoxVisible[i] && !UiOverlayActive();
                string cue = TileCueFor(i);
                PlaceBox(promptBoxes[i], promptBoxRects[i], vis, cue, true);
                if (vis) promptBoxes[i].Enabled = true;
            }
            PlaceBox(chatBox, chatBoxRect, chatBoxShow, "输入消息或目标（Enter 发送，Shift+Enter 换行）…", true);
            PlaceBox(dockChatBox, dockChatBoxRect, dockChatBoxShow, "给 BTX Bot 下达目标（Enter 发送）…", true);
            PlaceBox(filterBox, filterBoxRect, filterBoxShow, "筛选列表…");
            PlaceBox(commitBox, commitBoxRect, commitBoxShow, "填写提交说明 (Commit message)…");

            // Draw window outer frame
            Kit.DrawRect(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Theme.Dark ? Color.FromArgb(30, 44, 72) : Color.FromArgb(58, 96, 138), 1f);

            // Overlay layers in z-order (only top-most active shown for mutually exclusive)
            g.ResetClip();
            g.ResetTransform();
            DrawOverlays(g);

            // 格点悬浮介绍层（组件清晰表现 + 浮动介绍卡）
            g.ResetClip();
            g.ResetTransform();
            DrawHoverIntro(g);

            // Toast
            g.ResetClip();
            g.ResetTransform();
            if (Environment.TickCount < toastUntil && !string.IsNullOrEmpty(toastText)) DrawToastWithUndo(g);

            // Native Win7-style tooltip
            if (!suppressTooltips && !string.IsNullOrEmpty(hoverTip) && hoveredIntro == null && menuItems == null && modal == "" && Environment.TickCount - hoverTipSince > 650 && hoverTipSince > 0)
            {
                Font hf = Theme.F(8.5f);
                float tw = Math.Min(380, Gfx.Measure(g, hoverTip, hf).Width + 18);
                float th = hoverTip.Length > 34 ? 44 : 26;
                float tx = Math.Min(Width - tw - 8, mousePos.X + 14), ty = Math.Min(Height - th - 48, mousePos.Y + 20);
                RectangleF tr = new RectangleF(tx, ty, tw, th);
                Gfx.Shadow(g, tr, 3);
                Kit.FillGrad(g, tr, 3, Color.FromArgb(255, 255, 252), Color.FromArgb(252, 250, 232));
                Kit.DrawRR(g, tr, 3, Color.FromArgb(142, 142, 130), 1f);
                Kit.Text(g, hoverTip, new RectangleF(tr.X + 8, tr.Y, tr.Width - 14, tr.Height), hf, Color.FromArgb(40, 40, 40), StringAlignment.Near, StringAlignment.Center, true);
            }

            PlaceModalBoxes();
            PlaceShellBoxes();
        }

        private string TileCueFor(int i)
        {
            string id = promptBoxes[i].Tag as string;
            Session s = eng.GetSession(id);
            if (s == null) return "输入指令，回车发送…";
            if (s.Kind == "terminal") return "输入本机命令（如 dir、git status），回车执行…";
            if (s.State == "NeedsYou") return "输入你的回答，或直接点击上方选项按钮…";
            if (s.State == "Running") return "Agent 运行中：继续输入可排队下一条指令…";
            return "继续发送指令，或 /compact 压缩上下文…";
        }

        private void DrawTitleBar(Graphics g)
        {
            titleBarRect = new RectangleF(1, 1, Width - 2, 33);
            Kit.GlassBar(g, titleBarRect, false);
            // App logo + title (left)
            Gfx.Mascot(g, new RectangleF(10, 6, 23, 22), RunningCount > 0 ? "running" : "idle");
            Kit.Text(g, "BTX", new RectangleF(40, 0, 36, 34), Theme.FL(11f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, "第一代 · 多智能体协作工作台", new RectangleF(78, 0, 280, 34), Theme.F(9f), Theme.Dark ? Color.FromArgb(220, 230, 246) : Color.FromArgb(24, 48, 82));

            // Space switcher chip in titlebar
            RectangleF spChip = new RectangleF(336, 6, 172, 22);
            SpaceInfo sp = eng.CurrentSpace;
            Kit.FillRR(g, spChip, 5, Color.FromArgb(70, 255, 255, 255));
            Kit.DrawRR(g, spChip, 5, Color.FromArgb(110, 80, 130, 185), 1f);
            Gfx.Icon(g, "home", spChip.X + 13, spChip.Y + 11, 12, Theme.Accent);
            Kit.Text(g, sp.Name, new RectangleF(spChip.X + 24, spChip.Y, spChip.Width - 44, spChip.Height), Theme.F(8.5f), Theme.Ink);
            Gfx.Icon(g, "chevD", spChip.Right - 12, spChip.Y + 11, 10, Theme.Sub);
            RegHit(spChip, "title-space", () => OpenSpaceMenu(spChip), "切换 Host / 空间（本机、协作、云端）");
            RegIntro(spChip, "title-space", "home", "空间切换 · " + sp.Name, "标题栏 · Host", "切换 Host / 空间（本机、协作、云端）。每个空间拥有独立的会话、频道、成员与自动化。", "", "当前：" + sp.Name + " · " + (sp.IsCollab ? "协作空间" : (sp.Kind == "SSH" ? "SSH 空间" : "个人空间")) + " · 成员 " + sp.MemberCount + " 人");

            // Turn Island at top center (Mira signature, Aero glass pill)
            if (eng.State.TurnIslandVisible)
            {
                string tState = NeedsYouCount > 0 ? "NeedsYou" : (RunningCount > 0 ? "running" : "idle");
                string label = NeedsYouCount > 0 ? $"{NeedsYouCount} 个待你回答 · {RunningCount} 运行中" : (RunningCount > 0 ? $"{RunningCount} 个 Agent 正在运行" : "所有会话待命");
                Font lf = Theme.F(8.5f, FontStyle.Bold);
                float w = Gfx.Measure(g, label, lf).Width + 56;
                turnIslandRect = new RectangleF((Width - w) / 2f + 40, 5, w, 24);
                bool h = Hov(turnIslandRect) || showTurnIsland;
                Kit.FillGrad(g, turnIslandRect, 12, h ? Color.FromArgb(250, 255, 255, 255) : Color.FromArgb(190, 255, 255, 255), h ? Color.FromArgb(235, 214, 232, 250) : Color.FromArgb(160, 214, 232, 250));
                Kit.DrawRR(g, turnIslandRect, 12, showTurnIsland ? Theme.Accent : Color.FromArgb(130, 255, 255, 255), showTurnIsland ? 1.5f : 1f);
                Kit.DrawRR(g, turnIslandRect, 12, Color.FromArgb(90, 80, 130, 185), 1f);
                Gfx.Mascot(g, new RectangleF(turnIslandRect.X + 7, turnIslandRect.Y + 4, 17, 16), tState);
                Kit.Text(g, label, new RectangleF(turnIslandRect.X + 29, turnIslandRect.Y, turnIslandRect.Width - 36, turnIslandRect.Height), lf, NeedsYouCount > 0 ? Color.FromArgb(168, 90, 0) : Theme.Ink);
                RegHit(turnIslandRect, "turn-island", () => { showTurnIsland = !showTurnIsland; showNotifications = false; showCalendar = false; }, "Turn Island · 查看并直接回答进行中的 Agent", null, false);
                RegIntro(turnIslandRect, "turn-island", "spark", "Turn Island · 进行中", "实时运行状态", "汇总正在运行的 Agent 与「待你回答」的会话；点击展开面板，可直接回答问题或让 Agent 继续。", "", label);
            }
            else turnIslandRect = RectangleF.Empty;

            // Caption buttons (classic Win7 proportions & gel gloss)
            closeRect = new RectangleF(Width - 48, 1, 47, 25);
            maxRect = new RectangleF(Width - 78, 1, 30, 25);
            minRect = new RectangleF(Width - 108, 1, 30, 25);

            DrawCaptionButton(g, minRect, "minimize", false);
            DrawCaptionButton(g, maxRect, WindowState == FormWindowState.Maximized ? "restore" : "maximize", false);
            DrawCaptionButton(g, closeRect, "close", true);

            RegHit(minRect, "cap-min", () => WindowState = FormWindowState.Minimized, "最小化");
            RegHit(maxRect, "cap-max", () => { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; }, "最大化 / 还原");
            RegHit(closeRect, "cap-close", () => Close(), "关闭 BTX");
        }

        private void DrawCaptionButton(Graphics g, RectangleF r, string kind, bool isClose)
        {
            bool h = Hov(r);
            Color bgTop = isClose ? (h ? Color.FromArgb(247, 170, 140) : Color.FromArgb(196, 82, 66)) : (h ? Color.FromArgb(225, 243, 255) : Color.FromArgb(135, 190, 235));
            Color bgBot = isClose ? (h ? Color.FromArgb(198, 58, 38) : Color.FromArgb(152, 42, 32)) : (h ? Color.FromArgb(135, 195, 245) : Color.FromArgb(78, 136, 200));
            Kit.FillGrad(g, r, 3.5f, bgTop, bgBot);
            Kit.DrawRR(g, r, 3.5f, isClose ? Color.FromArgb(125, 36, 28) : Color.FromArgb(72, 112, 160), 1f);
            Kit.FillRR(g, new RectangleF(r.X + 2, r.Y + 2, r.Width - 4, 9), 2, Color.FromArgb(75, 255, 255, 255));
            Color ic = isClose ? Color.White : Color.FromArgb(22, 42, 70);
            string iconName = kind == "minimize" ? "minus" : (kind == "close" ? "close" : kind);
            Gfx.Icon(g, iconName, r.X + r.Width / 2, r.Y + r.Height / 2, kind == "minimize" ? 13 : 12, ic);
        }

        private void DrawToolAddressBar(Graphics g)
        {
            RectangleF bar = new RectangleF(1, 34, Width - 2, 38);
            if (!Theme.Flat) Kit.FillGrad(g, bar, 0, Theme.Dark ? Color.FromArgb(38, 46, 64) : Color.FromArgb(242, 248, 253), Theme.Dark ? Color.FromArgb(30, 38, 54) : Color.FromArgb(221, 236, 250));
            else using (SolidBrush b = new SolidBrush(Color.FromArgb(235, 242, 250))) g.FillRectangle(b, bar);
            Kit.Line(g, 1, 71.5f, Width - 1, 71.5f, Color.FromArgb(122, 156, 192), 1f);

            // Back / Forward Win7 glossy round glass buttons
            backRect = new RectangleF(10, 39, 28, 28);
            fwdRect = new RectangleF(41, 39, 28, 28);
            DrawRoundGlassCircle(g, backRect, "back", navBack.Count > 0);
            DrawRoundGlassCircle(g, fwdRect, "forward", navForward.Count > 0);
            RegHit(backRect, "nav-back", GoBack, "返回上一页");
            RegHit(fwdRect, "nav-fwd", GoForward, "前进到下一页");
            RegIntro(backRect, "nav-back", "back", "返回", "历史导航", "回到上一页；页面切换会播放「网格骨架 → 格点」的入场解构动画。", "", navBack.Count > 0 ? ("可返回 " + navBack.Count + " 步") : "没有更早的访问记录");
            RegIntro(fwdRect, "nav-fwd", "forward", "前进", "历史导航", "前进到下一页（返回后可用）。", "", navForward.Count > 0 ? ("可前进 " + navForward.Count + " 步") : "没有可前进的记录");

            // Address bar with breadcrumb segments (Win7 Explorer style)
            float rightReserve = 350;
            addrBarRect = new RectangleF(80, 40, Math.Max(220, Width - 80 - rightReserve), 26);
            Kit.FillRR(g, addrBarRect, 4, Theme.Dark ? Color.FromArgb(40, 44, 54) : Color.White);
            Kit.DrawRR(g, addrBarRect, 4, Hov(addrBarRect) ? Color.FromArgb(110, 168, 224) : Color.FromArgb(150, 176, 206), 1f);
            Kit.DrawRR(g, new RectangleF(addrBarRect.X + 1, addrBarRect.Y + 1, addrBarRect.Width - 2, addrBarRect.Height - 2), 3, Theme.Dark ? Color.FromArgb(20, 20, 26, 34) : Color.FromArgb(60, 120, 145, 180), 1f);
            Gfx.Mascot(g, new RectangleF(addrBarRect.X + 6, addrBarRect.Y + 4, 18, 18), "running");
            float bx = addrBarRect.X + 30;
            Kit.Text(g, "BTX 空间", new RectangleF(bx, addrBarRect.Y, 66, 26), Theme.F(9f), Theme.Ink); bx += 66;
            Gfx.Icon(g, "chevR", bx, addrBarRect.Y + 13, 10, Theme.Dim); bx += 14;
            Kit.Text(g, eng.CurrentSpace.Name, new RectangleF(bx, addrBarRect.Y, 110, 26), Theme.F(9f), Theme.Ink); bx += 112;
            Gfx.Icon(g, "chevR", bx, addrBarRect.Y + 13, 10, Theme.Dim); bx += 14;
            Kit.Text(g, PageTitle(page), new RectangleF(bx, addrBarRect.Y, Math.Max(80, addrBarRect.Right - bx - 24), 26), Theme.F(9f, FontStyle.Bold), Theme.Accent);
            Gfx.Icon(g, "chevD", addrBarRect.Right - 14, addrBarRect.Y + 13, 11, Theme.Sub);
            RegHit(addrBarRect, "addr-bar", () => OpenMenu(addrBarRect, new List<MenuOption>
            {
                MenuOption.Of("Chats · 消息与 Bot 派单", "chat", "Ctrl+1", () => Navigate("chats")),
                MenuOption.Of("Sessions · 并行会话", "sessions", "Ctrl+2", () => Navigate("sessions")),
                MenuOption.Of("Work items · 工作项", "items", "Ctrl+3", () => Navigate("items")),
                MenuOption.Of("Library · 资料库", "library", "", () => Navigate("library")),
                MenuOption.Of("Workspaces · 文件与 Git", "git", "", () => Navigate("workspaces")),
                MenuOption.Of("Members · 成员与助手", "members", "", () => Navigate("members")),
                MenuOption.Of("Automations · 自动化", "auto", "", () => Navigate("automations"))
            }), "点击跳转到任意工作台页面");
            RegIntro(addrBarRect, "addr-bar", "home", "地址栏 · 面包屑", "当前路径", "显示 BTX 空间 → 空间名 → 当前页面；点击可直接跳转到任意工作台页面。", "", "当前：" + eng.CurrentSpace.Name + " / " + PageTitle(page), null, "点击打开页面跳转菜单");

            // Refresh button
            refreshRect = new RectangleF(addrBarRect.Right + 5, 40, 28, 26);
            if (Hov(refreshRect)) Kit.DrawRR(g, refreshRect, 4, Color.FromArgb(140, 190, 235), 1f);
            Gfx.Icon(g, "refresh", refreshRect.X + 14, refreshRect.Y + 13, 14, Theme.Sub);
            RegHit(refreshRect, "refresh", () => { eng.LoadFolder(eng.ActiveFolder); Toast("已刷新当前工作区目录与状态"); }, "刷新列表");
            RegIntro(refreshRect, "refresh", "refresh", "刷新当前工作区", "工作区文件与 Git 状态", "重新读取当前工作目录文件树，并刷新真实 git 状态。", "", "当前工作区：" + eng.ActiveFolder);

            // Top search box (opens Command Palette)
            float sx = addrBarRect.Right + 40;
            topSearchRect = new RectangleF(sx, 40, Math.Max(150, Width - 48 - sx), 26);
            Kit.FillRR(g, topSearchRect, 4, Theme.Dark ? Color.FromArgb(40, 44, 54) : Color.White);
            Kit.DrawRR(g, topSearchRect, 4, Color.FromArgb(150, 176, 206), 1f);
            Gfx.Icon(g, "search", topSearchRect.X + 14, topSearchRect.Y + 13, 13, Theme.Sub);
            Kit.Text(g, "搜索会话、消息或命令…", new RectangleF(topSearchRect.X + 26, topSearchRect.Y, topSearchRect.Width - 88, 26), Theme.F(8.5f), Theme.Dim);
            Gfx.Pill(g, topSearchRect.Right - 58, topSearchRect.Y + 4, "Ctrl+K", Theme.PanelAlt, Theme.Sub, Color.Empty, Theme.FL(7.8f));
            RegHit(topSearchRect, "top-search", TogglePalette, "打开命令面板（等待你处理的会话优先）");
            RegIntro(topSearchRect, "top-search", "search", "命令面板 · 全局搜索", "搜索与跳转", "搜索页面、空间、频道、会话正文与命令；等待你处理的会话优先排序，回车直达。", "Ctrl+K", "当前空间 " + eng.CurrentSpace.Name + " · " + eng.VisibleSessions().Count + " 个会话可检索");

            // Charms quick trigger on far right of address bar (Win8 hint)
            RectangleF charmsBtn = new RectangleF(Width - 38, 39, 28, 28);
            if (Hov(charmsBtn) || charmsMode != "") Kit.Win7Selection(g, charmsBtn, false);
            Gfx.Icon(g, "gear", charmsBtn.X + 14, charmsBtn.Y + 14, 15, charmsMode != "" ? Theme.Accent : Theme.Sub);
            RegHit(charmsBtn, "charms-trigger", () => { charmsMode = charmsMode == "" ? "settings" : ""; CloseOtherPopups(); }, "Win8 超级按钮栏 Charms（搜索 / 共享 / 开始 / 设备 / 设置）", null, false);
            RegIntro(charmsBtn, "charms-trigger", "gear", "Charms · 超级按钮栏", "Win8 快捷栏", "Win8 风格的右侧 Charms：搜索 / 共享 / 开始 / 设备 / 设置 五个入口，从屏幕右缘滑出。", "F8", "当前皮肤：" + (Theme.Dark ? "Aero 暗夜" : (Theme.Flat ? "Metro 纯色" : "Aero 暖白")));
        }

        private void CloseOtherPopups()
        {
            menuItems = null; showStart = false; showTurnIsland = false; showNotifications = false; showCalendar = false; showPalette = false;
        }

        private void DrawRoundGlassCircle(Graphics g, RectangleF r, string icon, bool enabled)
        {
            bool h = Hov(r);
            if (h || !enabled)
            {
                Kit.FillGrad(g, r, r.Width / 2f, h ? Color.FromArgb(230, 246, 255) : Color.FromArgb(210, 232, 250), h ? Color.FromArgb(140, 198, 244) : Color.FromArgb(170, 206, 236));
                Kit.DrawRR(g, r, r.Width / 2f, h ? Color.FromArgb(72, 134, 198) : Color.FromArgb(120, 156, 196), 1f);
                Gfx.FillEllipse(g, r.X + 3, r.Y + 2, r.Width - 6, r.Height * 0.4f, Color.FromArgb(95, 255, 255, 255));
            }
            Gfx.Icon(g, icon, r.X + r.Width / 2, r.Y + r.Height / 2, 13, enabled ? Theme.Dark ? Color.FromArgb(190, 220, 255) : Color.FromArgb(28, 66, 118) : Color.FromArgb(150, 165, 182));
        }

        private void FillEllipseBg(Graphics g, float x, float y, float w, float h, Color c) => Gfx.FillEllipse(g, x, y, w, h, c);

        public static string PageTitle(string p)
        {
            switch (p)
            {
                case "chats": return "Chats · 消息与派单";
                case "sessions": return "Sessions · 并行会话";
                case "items": return "Work items · 工作项";
                case "library": return "Library";
                case "workspaces": return "Workspaces · 工作区与 Git";
                case "members": return "Members · 成员与助手";
                case "automations": return "Automations · 自动化";
                case "getstarted": return "Get started · 新手引导";
                default: return p;
            }
        }

        // ---------------- Left icon rail (Win8 sapphire glass strip + Mira 7 pages) ----------------
        private void DrawLeftRail(Graphics g, RectangleF body)
        {
            RectangleF rail = new RectangleF(0, body.Y, 58, body.Height);
            if (!Theme.Flat)
            {
                using (LinearGradientBrush b = new LinearGradientBrush(new PointF(0, rail.Y), new PointF(rail.Right, rail.Y), Color.FromArgb(28, 58, 108), Color.FromArgb(17, 36, 72)))
                    g.FillRectangle(b, rail);
            }
            else
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(26, 52, 98))) g.FillRectangle(b, rail);
            }
            Kit.Line(g, 57.5f, rail.Y, 57.5f, rail.Bottom, Color.FromArgb(110, 120, 180, 245), 1f);
            Lattice.RailDeco(g, rail, true);

            SpaceInfo sp = eng.CurrentSpace;
            // 1. 顶部空间图标 → 空间菜单
            RectangleF spaceAv = new RectangleF(10, rail.Y + 10, 38, 38);
            Kit.FillRR(g, spaceAv, 9, Color.FromArgb(sp.ColorArgb));
            Kit.DrawRR(g, spaceAv, 9, Color.FromArgb(170, 255, 255, 255), 1.3f);
            string sInit = string.IsNullOrEmpty(sp.Name) ? "S" : sp.Name.Substring(0, 1);
            Kit.Text(g, sInit, spaceAv, Theme.F(14f, FontStyle.Bold), Color.White, StringAlignment.Center, StringAlignment.Center, false, false);
            Color dotCol = sp.Kind == "SSH" ? Color.FromArgb(128, 92, 210) : (sp.IsCollab ? Color.FromArgb(20, 164, 152) : Color.FromArgb(44, 182, 108));
            RectangleF dotR = new RectangleF(spaceAv.Right - 8, spaceAv.Bottom - 8, 13, 13);
            Gfx.FillEllipse(g, dotR.X + 1, dotR.Y + 1, dotR.Width - 2, dotR.Height - 2, Color.White);
            Gfx.FillEllipse(g, dotR.X + 3, dotR.Y + 3, dotR.Width - 6, dotR.Height - 6, dotCol);
            RegHit(spaceAv, "rail-space", () => OpenSpaceMenuNew(spaceAv), "当前空间：" + sp.Name + "（点击打开空间菜单：切换空间 / Space settings / Make it a collab space）");
            RegIntro(spaceAv, "rail-space", "home", "空间 · " + sp.Name, "左侧轨道 · 空间切换", "点击打开空间菜单：切换空间、Space settings、开启协作空间。不同空间拥有独立的会话、频道与成员。", "", "类型：" + (sp.IsCollab ? "协作空间" : (sp.Kind == "SSH" ? "SSH 空间" : "个人空间")) + " · 成员 " + sp.MemberCount + " 人");

            string[] ids = { "chats", "sessions", "items", "library", "workspaces", "members", "automations" };
            string[] icons = { "chat", "sessions", "items", "library", "git", "members", "auto" };
            string[] labels = { "消息", "会话", "工作项", "资料库", "工作区", "成员", "自动化" };

            bool chatAllowed = CoreLogic.IsBotSharedChatAvailable(sp, "New");
            float y = rail.Y + 64;
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i]; string ic = icons[i]; string lbl = labels[i];
                RectangleF r = new RectangleF(5, y, 48, 50);
                bool chatBlocked = id == "chats" && !chatAllowed;
                bool active = page == id && !showMetro && !chatBlocked;
                bool hov = Hov(r);
                if (active)
                {
                    Kit.FillGrad(g, r, 6, Color.FromArgb(105, 160, 230), Color.FromArgb(48, 96, 180));
                    Kit.DrawRR(g, r, 6, Color.FromArgb(190, 225, 255), 1.2f);
                    Kit.FillRR(g, new RectangleF(r.X + 2, r.Y + 2, r.Width - 4, 20), 4, Color.FromArgb(60, 255, 255, 255));
                }
                else if (hov)
                {
                    Kit.FillRR(g, r, 6, Color.FromArgb(42, 255, 255, 255));
                    Kit.DrawRR(g, r, 6, Color.FromArgb(80, 255, 255, 255), 1f);
                }
                Color iconCol = chatBlocked ? Color.FromArgb(120, 170, 195, 225) : Color.White;
                Gfx.Icon(g, ic, r.X + 24, r.Y + 19, 19, iconCol);
                if (chatBlocked) Gfx.Icon(g, "lock", r.X + 35, r.Y + 28, 10, Color.FromArgb(255, 210, 120));
                Kit.Text(g, lbl, new RectangleF(r.X, r.Y + 32, r.Width, 16), Theme.F(7.4f), chatBlocked ? Color.FromArgb(130, 200, 215, 235) : Color.FromArgb(active || hov ? 255 : 205, 235, 244, 255), StringAlignment.Center);
                int badge = 0;
                if (id == "chats" && chatAllowed) badge = eng.VisibleChannels().Sum(c => c.Unread);
                if (id == "items") badge = eng.VisibleWorkItems().Count(w => w.State == "NeedsYou" && !w.Archived);
                if (badge > 0)
                {
                    string bt = badge > 99 ? "99" : badge.ToString();
                    Kit.FillRR(g, new RectangleF(r.Right - 20, r.Y + 3, 17, 14), 7, Color.FromArgb(228, 78, 58));
                    Kit.Text(g, bt, new RectangleF(r.Right - 20, r.Y + 3, 17, 14), Theme.FL(7.5f, FontStyle.Bold), Color.White, StringAlignment.Center);
                }
                RegHit(r, "rail-" + id, () =>
                {
                    if (id == "chats") TryOpenChatRespectingRules("page");
                    else Navigate(id);
                }, chatBlocked ? lbl + "（当前空间无聊天：点击了解规则）" : (lbl + " · " + PageTitle(id)));
                string iDesc, iLive, iShort = "";
                string iTitle;
                switch (id)
                {
                    case "chats":
                        iTitle = "消息 · Chats";
                        iDesc = "BTX Bot 与各频道的消息流。给 Bot 发一句话，真实 AI 大脑会先理解意图，再决定直接回复、拆单派给助手或创建定时自动化。";
                        iShort = "Ctrl+1";
                        iLive = chatBlocked ? "当前空间没有聊天（点击查看规则）" : ("未读 " + eng.VisibleChannels().Sum(c => c.Unread) + " 条 · " + eng.VisibleChannels().Count + " 个频道");
                        break;
                    case "sessions":
                        iTitle = "会话 · Sessions";
                        iDesc = "并行会话舞台：多窗格同时驾驶真实的 Claude Code / Codex CLI 会话，支持分屏、Group 分组与 Turn Island 待你回答。";
                        iShort = "Ctrl+2";
                        iLive = "会话 " + eng.VisibleSessions().Count + " 个 · 运行中 " + RunningCount + " · 待你回答 " + NeedsYouCount;
                        break;
                    case "items":
                        iTitle = "工作项 · Work items";
                        iDesc = "按目标归组的工作项。AI 大脑派单后，在此追踪每个任务的进度、状态与结果回流。";
                        iShort = "Ctrl+3";
                        iLive = "共 " + eng.VisibleWorkItems().Count + " 项 · 待你处理 " + NeedsYouCount + " 项";
                        break;
                    case "library":
                        iTitle = "资料库 · Library";
                        iDesc = "成果归档：Bot 与助手交付的文档、笔记与导出成果，支持 Metro 磁贴与 Win7 详细信息两种视图。";
                        iLive = "资料 " + eng.State.Library.Count + " 份";
                        break;
                    case "workspaces":
                        iTitle = "工作区 · Workspaces";
                        iDesc = "浏览工作区文件、查看真实 git diff 与提交历史，并用真实 git 命令提交。";
                        iLive = "当前工作区：" + eng.ActiveFolder;
                        break;
                    case "members":
                        iTitle = "成员 · Members";
                        iDesc = "管理成员与助手名册：职责、执行器、模型与专长——AI 大脑派单时按这份名册选择助手。";
                        iLive = "成员 " + (eng.State.MembersRoster != null ? eng.State.MembersRoster.Count : 0) + " 人 · 助手 " + (eng.State.Assistants != null ? eng.State.Assistants.Count : 0) + " 位";
                        break;
                    default:
                        iTitle = "自动化 · Automations";
                        iDesc = "定时任务：按计划自动开启真实 Agent 会话；AI 大脑以 schedule 意图创建的自动化也会出现在这里。";
                        iLive = "共 " + eng.State.Automations.Count + " 条 · 已启用 " + eng.State.Automations.Count(a => a.Enabled) + " 条";
                        break;
                }
                RegIntro(r, "rail-" + id, ic, iTitle, "导航 · 左侧轨道", iDesc, iShort, iLive, null, chatBlocked ? "点击了解聊天规则" : "点击打开");
                y += 55;
            }

            // 2. 底部圆形头像 → 头像菜单
            string meName = string.IsNullOrEmpty(eng.State.ActiveMemberName) ? "你" : eng.State.ActiveMemberName;
            RectangleF me = new RectangleF(11, rail.Bottom - 50, 36, 36);
            Kit.Avatar(g, me, meName == "观察员访客" ? "观" : meName.Substring(0, 1), meName == "你" ? Color.FromArgb(40, 150, 140) : Color.FromArgb(98, 92, 198), false);
            using (Pen cp = new Pen(Color.FromArgb(200, 230, 255), 1.2f)) g.DrawEllipse(cp, me.X + 1, me.Y + 1, me.Width - 2, me.Height - 2);
            Gfx.FillEllipse(g, me.Right - 10, me.Bottom - 10, 9, 9, meName == "观察员访客" ? Color.FromArgb(235, 170, 50) : Color.FromArgb(56, 196, 104));
            RegHit(me, "rail-me", () => OpenAvatarMenuNew(new RectangleF(me.X, me.Top - 10, me.Width, me.Height)), "账户与空间菜单（当前身份：" + meName + " · " + eng.CurrentMemberRole() + "）：Agents / Models / Plugins / Usage / Appearance / Get started / 身份切换");
            RegIntro(me, "rail-me", "members", "账户 · " + meName, "身份与菜单", "账户与身份菜单：Agents / Models / Plugins / AI 大脑 / Usage / Appearance / Get started 与身份切换（观察员访客受权限规则限制）。", "", "当前身份：" + eng.CurrentMemberRole() + " · " + meName, Theme.MetroTeal);
        }

        // ---------------- Right tool rail ----------------
        private int cachedPagePortCount = 0;
        private int lastPortProbeTick = 0;

        private void DrawRightRail(Graphics g, RectangleF r)
        {
            if (!Theme.Flat) Kit.FillGrad(g, r, 0, Theme.Dark ? Color.FromArgb(34, 38, 48) : Color.FromArgb(246, 249, 253), Theme.Dark ? Color.FromArgb(26, 30, 40) : Color.FromArgb(230, 238, 248));
            else using (SolidBrush b = new SolidBrush(Color.FromArgb(235, 240, 248))) g.FillRectangle(b, r);
            Kit.Line(g, r.X, r.Y, r.X, r.Bottom, Theme.Border, 1f);
            Lattice.RailDeco(g, r, false);

            SpaceInfo sp = eng.GetCurrentSpace();
            float y = r.Y + 10;

            // ---- 上半条件工具入口 ----
            // 1) Robot：在 Sessions 页打开伴随聊天列；在其他页列出派给助手的工作项
            RectangleF botR = new RectangleF(r.X + 6, y, 38, 40);
            bool botActive = rightDock == "bot";
            DrawRightRailBtnBg(g, botR, botActive);
            if (botActive) Gfx.Mascot(g, new RectangleF(botR.X + 9, botR.Y + 10, 20, 20), "running");
            else Gfx.Mascot(g, new RectangleF(botR.X + 9, botR.Y + 10, 20, 20), RunningCount > 0 ? "running" : "idle");
            int nNeedsYou = eng.VisibleSessions().Count(s => s.State == "NeedsYou" && !s.Archived);
            if (nNeedsYou > 0)
            {
                Kit.FillRR(g, new RectangleF(botR.Right - 14, botR.Y + 2, 15, 15), 7, Color.FromArgb(228, 78, 58));
                Kit.Text(g, Math.Min(9, nNeedsYou).ToString(), new RectangleF(botR.Right - 14, botR.Y + 2, 15, 15), Theme.FL(7f, FontStyle.Bold), Color.White, StringAlignment.Center);
            }
            RegHit(botR, "rrail-bot", () =>
            {
                bool botChatOk = CoreLogic.IsBotSharedChatAvailable(sp, "New");
                if (page == "sessions" && botChatOk)
                {
                    if (rightDock == "bot" && botDockTab == 0) rightDock = "none";
                    else { rightDock = "bot"; botDockTab = 0; }
                }
                else
                {
                    if (rightDock == "bot" && botDockTab == 1) rightDock = "none";
                    else { rightDock = "bot"; botDockTab = 1; }
                    if (!botChatOk && page == "sessions") Toast("当前空间没有 Bot 聊天：已打开助手工作项面板（Chat 聊天列仅在支持聊天的空间可用）。");
                }
                pageScroll = 0;
            }, page == "sessions" ? "Robot · BTX Bot 伴随对话列（当前页为 Sessions）" : "Robot · 派给助手的工作项列表（当前不在 Sessions 页）");
            RegIntro(botR, "rrail-bot", "bot", "Robot · BTX Bot", "右侧轨道 · 伴随栏", page == "sessions" ? "打开伴随对话列，在 Sessions 页直接和 BTX Bot 对话：真实 AI 大脑理解意图、回复或派单。" : "打开派给助手的工作项列表，追踪每个任务的进度与结果回流。", "", "待你回答 " + nNeedsYou + " · 运行中 " + RunningCount);
            y += 46;

            // 2) Overview
            RectangleF ovR = new RectangleF(r.X + 6, y, 38, 40);
            bool ovOn = rightDock == "overview";
            DrawRightRailBtnBg(g, ovR, ovOn);
            Gfx.Icon(g, "grid", ovR.X + 19, ovR.Y + 20, 19, ovOn ? Color.White : Theme.Sub);
            RegHit(ovR, "rrail-overview", () => { rightDock = ovOn ? "none" : "overview"; pageScroll = 0; }, "概览 Overview（按空间统计会话、槽位与并发）");
            RegIntro(ovR, "rrail-overview", "grid", "Overview · 空间概览", "右侧轨道 · 统计", "按空间统计会话、槽位、并发与运行状态，一眼看清当前 High-level 概况。", "", "会话 " + eng.VisibleSessions().Count + " 个 · 运行中 " + RunningCount);
            y += 46;

            // 3) Remote desktop · Running pages（有本地监听开发端口时带绿点提示）
            if (Environment.TickCount - lastPortProbeTick > 4000)
            {
                lastPortProbeTick = Environment.TickCount;
                cachedPagePortCount = 0;
                try
                {
                    var ports = new HashSet<int>(System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(ep => ep.Port));
                    foreach (int p in new[] { 3000, 3001, 4200, 5173, 5174, 8000, 8080, 8888, 9000 }) if (ports.Contains(p)) cachedPagePortCount++;
                }
                catch { }
            }
            RectangleF pgR = new RectangleF(r.X + 6, y, 38, 40);
            bool pgOn = rightDock == "pages";
            DrawRightRailBtnBg(g, pgR, pgOn);
            Gfx.Icon(g, "monitor", pgR.X + 19, pgR.Y + 20, 19, pgOn ? Color.White : Theme.Sub);
            if (cachedPagePortCount > 0)
            {
                using (SolidBrush gb = new SolidBrush(Color.FromArgb(50, 200, 110))) g.FillEllipse(gb, pgR.Right - 12, pgR.Y + 4, 9, 9);
            }
            RegHit(pgR, "rrail-pages", () => { rightDock = pgOn ? "none" : "pages"; pageScroll = 0; }, "Remote desktop · Running pages（实时探测本机监听网页端口并可在浏览器打开）");
            RegIntro(pgR, "rrail-pages", "monitor", "Running pages · 本机页面", "右侧轨道 · 实时探测", "实时探测本机监听中的开发端口（3000 / 5173 / 8000 …），并可一键在浏览器中打开。", "", cachedPagePortCount > 0 ? ("检测到 " + cachedPagePortCount + " 个监听端口") : "未检测到常见开发端口");
            y += 46;

            // 4) Get started —— 仅未完成且未点 Later 时显示（条件入口）
            if (eng.State.GetStartedStep < 3 && !eng.State.GetStartedDismissed)
            {
                RectangleF gsR = new RectangleF(r.X + 6, y, 38, 40);
                bool gsOn = page == "getstarted";
                DrawRightRailBtnBg(g, gsR, gsOn);
                Gfx.Icon(g, "spark", gsR.X + 19, gsR.Y + 20, 19, gsOn ? Color.White : Theme.MetroAmber);
                Kit.FillRR(g, new RectangleF(gsR.Right - 14, gsR.Y + 2, 15, 15), 7, Theme.MetroAmber);
                Kit.Text(g, (3 - eng.State.GetStartedStep).ToString(), new RectangleF(gsR.Right - 14, gsR.Y + 2, 15, 15), Theme.FL(7.2f, FontStyle.Bold), Color.White, StringAlignment.Center);
                RegHit(gsR, "rrail-getstarted", () => { Navigate("getstarted"); }, "Get started 新手引导（剩余 " + (3 - eng.State.GetStartedStep) + " 步；点 Later 后隐藏此图标）");
                RegIntro(gsR, "rrail-getstarted", "spark", "Get started · 新手引导", "右侧轨道 · 条件入口", "三步上手 BTX：认识工作台、创建空间、驾驶第一个真实会话。完成后此图标自动隐藏。", "", "剩余 " + (3 - eng.State.GetStartedStep) + " 步", Theme.MetroAmber);
            }

            // ---- 下半固定沉底四入口（顺序固定：Credit / Notifications / Appearance / Feedback）----
            float baseY = r.Bottom - 12 - 4 * 42;
            Kit.Line(g, r.X + 10, baseY - 9, r.Right - 10, baseY - 9, Theme.Dark ? Color.FromArgb(70, 90, 120) : Color.FromArgb(204, 218, 236), 1f);
            DrawRightUtil(g, new RectangleF(r.X + 6, baseY, 38, 34), "coin", "Credit · 额度与用量（三额度源 / 真实消耗 / 预算上限）", () => { rightDock = rightDock == "credit" ? "none" : "credit"; }, 0, rightDock == "credit",
                "Credit · 额度与用量", "查看三种额度源、真实消耗与预算上限；切换 New / Classic 不改变额度源。", "当前：" + eng.State.CreditMode + " · 余额 " + eng.State.CreditBalance, "点击打开额度面板");
            DrawRightUtil(g, new RectangleF(r.X + 6, baseY + 42, 38, 34), "bell", "Notifications · 通知中心（点击条目跳转对应会话并标记已读）", () => { bool want = !showNotifications; CloseTransient(); showNotifications = want; }, eng.Notices.Count(n => !n.Read), showNotifications,
                "Notifications · 通知中心", "查看工作项回流、权限确认与自动化执行结果；点击条目跳转对应会话并标记已读。", eng.Notices.Count(n => !n.Read) > 0 ? ("未读 " + eng.Notices.Count(n => !n.Read) + " 条 · 共 " + eng.Notices.Count + " 条") : ("全部已读 · 共 " + eng.Notices.Count + " 条"), "点击打开通知中心");
            DrawRightUtil(g, new RectangleF(r.X + 6, baseY + 84, 38, 34), "brush", "Appearance · 外观（首项切换 New / Classic 界面，切换材质与皮肤）", () => OpenAppearanceMenuNew(new RectangleF(r.X - 218, baseY + 60, 210, 34)), 0, false,
                "Appearance · 外观", "首项切换 New / Classic 界面，并可切换材质、皮肤与强调色；当前皮肤会即时生效并保存。", "当前：" + (Theme.Dark ? "Aero 暗夜" : (Theme.Flat ? "Metro 纯色" : "Aero 暖白")), "点击打开外观菜单");
            DrawRightUtil(g, new RectangleF(r.X + 6, baseY + 126, 38, 34), "feedback", "Feedback · 提交产品反馈（真实写入本机 ~/.btx/feedback 目录文件，支持打开所在目录）", () => { CloseTransient(); modal = "feedback"; }, 0, modal == "feedback",
                "Feedback · 产品反馈", "提交产品反馈：真实写入本机 ~/.btx/feedback 目录文件，支持打开所在目录。", "真实落盘 · 本机 ~/.btx/feedback", "点击填写反馈");
        }

        private void DrawRightRailBtnBg(Graphics g, RectangleF ir, bool active)
        {
            if (active)
            {
                if (!Theme.Flat) Kit.FillGrad(g, ir, 6, Color.FromArgb(52, 122, 224), Color.FromArgb(30, 86, 188));
                else Kit.FillRR(g, ir, 2, Theme.Accent);
                Kit.DrawRR(g, ir, 6, Color.FromArgb(22, 64, 150), 1f);
            }
            else if (Hov(ir)) Kit.Win7Selection(g, ir, true);
        }

        private void DrawRightUtil(Graphics g, RectangleF r, string icon, string tip, Action act, int badge = 0, bool active = false, string introTitle = null, string introDesc = null, string introLive = "", string introAction = "点击打开")
        {
            bool on = active || Hov(r);
            if (on) Kit.Win7Selection(g, r, active);
            Gfx.Icon(g, icon, r.X + r.Width / 2, r.Y + r.Height / 2, 17, active ? Theme.Accent : Theme.Sub);
            if (badge > 0) Gfx.FillEllipse(g, r.Right - 10, r.Y + 2, 8, 8, Color.FromArgb(228, 78, 58));
            RegHit(r, "rutil-" + icon, act, tip);
            if (introTitle != null)
                RegIntro(r, "rutil-" + icon, icon, introTitle, "右侧轨道 · 固定入口", introDesc, "", introLive, icon == "coin" ? Theme.MetroAmber : (icon == "bell" ? Theme.MetroCoral : (icon == "brush" ? Theme.MetroPurple : Theme.MetroTeal)), introAction);
        }

        // ---------------- Win7 Superbar (taskbar + orb + peek + tray) ----------------
        private List<RectangleF> taskButtonRects = new List<RectangleF>();
        private List<string> taskButtonSessionIds = new List<string>();
        private int peekIndex = -1;
        private int peekSince = 0;

        private void DrawTaskbar(Graphics g, RectangleF r)
        {
            Kit.GlassBar(g, r, true);
            Kit.Line(g, 0, r.Y + 1, Width, r.Y + 1, Color.FromArgb(160, 255, 255, 255), 1f);

            // Start Orb (slightly overhangs like real Win7 orb)
            startOrbRect = new RectangleF(6, r.Y - 3, 48, 48);
            Gfx.StartOrb(g, startOrbRect, Hov(startOrbRect), showStart);
            RegHit(startOrbRect, "start-orb", () => { showStart = !showStart; CloseOtherPopups(); if (showStart) modalBoxes[1].Clear(); }, "BTX 开始菜单（Win7 风格）");
            RegIntro(startOrbRect, "start-orb", "start", "开始 · BTX 开始菜单", "Win7 Superbar", "打开 Win7 风格开始菜单：程序列表、搜索框与锁定 / 关机入口。", "", "空间 " + eng.State.Spaces.Count + " 个 · 会话 " + eng.State.Sessions.Count + " 条", Theme.Accent, "点击打开开始菜单");

            // Metro Start quick tile button (Win8 bridge on taskbar!)
            metroTaskBtnRect = new RectangleF(58, r.Y + 5, 38, 34);
            DrawTaskButtonGlass(g, metroTaskBtnRect, showMetro || Hov(metroTaskBtnRect), showMetro);
            Gfx.Icon(g, "start", metroTaskBtnRect.X + 19, metroTaskBtnRect.Y + 17, 19, Color.White);
            RegHit(metroTaskBtnRect, "task-metro", () => { showMetro = !showMetro; CloseTransient(false); }, "Metro 开始屏幕 · 动态磁贴 (F12)");
            RegIntro(metroTaskBtnRect, "task-metro", "start", "Metro 开始屏幕", "Win8 动态磁贴", "Win8 动态磁贴开始屏：会话、工作项与资料库磁贴实时反映真实状态。", "F12", "会话 " + eng.VisibleSessions().Count + " · 工作项 " + eng.VisibleWorkItems().Count, Theme.MetroTeal, "点击打开 Metro 开始屏");

            // Task buttons: pinned Sessions pages + open session windows
            taskButtonRects.Clear(); taskButtonSessionIds.Clear();
            float x = 104;
            GroupModel gcur = CurGroup;
            string curPageLabel = page == "sessions" ? "Sessions · " + gcur.Name : PageTitle(page).Split('·')[0].Trim();
            RectangleF mainTask = new RectangleF(x, r.Y + 5, 186, 34);
            DrawTaskButtonGlass(g, mainTask, true, true);
            Gfx.Mascot(g, new RectangleF(mainTask.X + 9, mainTask.Y + 8, 18, 18), RunningCount > 0 ? "running" : "idle");
            Kit.Text(g, curPageLabel, new RectangleF(mainTask.X + 32, mainTask.Y, mainTask.Width - 40, mainTask.Height), Theme.F(8.8f, FontStyle.Bold), Color.White);
            RegHit(mainTask, "task-main", () =>
            {
                if (page == "sessions" && groups.Count > 1) { activeGroup = (activeGroup + 1) % groups.Count; }
                else if (page == "sessions") { showMetro = false; }
                else Navigate("sessions");
                CloseTransient(false);
            }, "BTX 主工作台（在会话页点击可切换分组 Group）");
            RegIntro(mainTask, "task-main", "bot", "主工作台 · " + curPageLabel, "Win7 任务按钮", "回到 Sessions 会话舞台；在会话页点击可在多个 Group 分组间切换。", "", "当前页面：" + PageTitle(page));
            x += mainTask.Width + 5;

            int shown = 0;
            peekIndex = -1;
            foreach (Session s in eng.State.Sessions.Where(s => s.Kind == "session" && !s.Archived && (s.IsPinned || s.State == "NeedsYou" || groups.SelectMany(gr => gr.Slots).Any(sl => sl.Items.Contains(s.Id)))).Take(5).ToList())
            {
                RectangleF tr = new RectangleF(x, r.Y + 5, 164, 34);
                taskButtonRects.Add(tr); taskButtonSessionIds.Add(s.Id);
                bool activeInStage = page == "sessions" && Enumerable.Range(0, LayoutSlotCount(CurGroup.Layout)).Any(i => CurGroup.GetIdAt(i) == s.Id);
                DrawTaskButtonGlass(g, tr, activeInStage || Hov(tr), activeInStage);
                Color agentC = s.AgentColor;
                Kit.FillRR(g, new RectangleF(tr.X + 9, tr.Y + 8, 18, 18), 4, agentC);
                Kit.Text(g, s.Agent.Contains("Codex") ? "Cx" : (s.Agent.Contains("Claude") ? "C" : (s.Agent.Contains("Gemini") ? "G" : "DS")), new RectangleF(tr.X + 9, tr.Y + 8, 18, 18), Theme.FL(8f, FontStyle.Bold), Color.White, StringAlignment.Center);
                Kit.Text(g, s.Title, new RectangleF(tr.X + 32, tr.Y + 1, tr.Width - 44, tr.Height), Theme.F(8.5f), Color.White);
                Color stc = Theme.StateColor(s.State);
                Gfx.FillEllipse(g, tr.X + 7, tr.Y + 4, 5, 5, stc);

                if (s.State == "NeedsYou" && !activeInStage)
                    Gfx.FillEllipse(g, tr.Right - 10, tr.Y + 5, 6, 6, Color.FromArgb(255, 186, 48));

                string sid = s.Id;
                RegHit(tr, "task-s-" + sid, () => { SelectSessionInStage(sid); showMetro = false; }, "打开会话：" + s.Title, () => OpenSessionContextMenu(s, tr));
                x += tr.Width + 5;
                shown++;
            }

            // Tray area (right)
            float tx = Width - 310;
            if (tx < x + 20) tx = x + 20;
            RectangleF trayBg = new RectangleF(tx - 8, r.Y + 5, Width - tx - 4, 34);
            // Data ownership shield chip (Mira: Your data stays yours)
            RectangleF lockChip = new RectangleF(tx, r.Y + 9, 92, 26);
            DrawTrayPill(g, lockChip);
            Gfx.Icon(g, "lock", lockChip.X + 13, lockChip.Y + 13, 12, Color.FromArgb(170, 230, 190));
            Kit.Text(g, "数据在本机", new RectangleF(lockChip.X + 22, lockChip.Y, 68, 26), Theme.F(8f), Color.White);
            RegHit(lockChip, "tray-lock", () => { try { System.Diagnostics.Process.Start("explorer.exe", eng.DataDir); } catch (Exception ex) { Toast("无法打开目录：" + ex.Message); } }, "数据只属于你：本机磁盘 " + eng.DataDir + "（点击在资源管理器中打开）");
            RegIntro(lockChip, "tray-lock", "lock", "数据在本机", "托盘 · 隐私", "所有状态保存于本机磁盘（state.json / ui.cfg / exports），点击在资源管理器中打开数据目录。", "", "数据目录：" + eng.DataDir, Theme.MetroTeal, "点击打开数据目录");

            RectangleF creditChip = new RectangleF(lockChip.Right + 5, r.Y + 9, 100, 26);
            DrawTrayPill(g, creditChip);
            Gfx.Icon(g, "coin", creditChip.X + 14, creditChip.Y + 13, 13, Color.FromArgb(255, 222, 120));
            string ct = eng.State.CreditMode == "本机账号" ? "本机账号计费" : ("点数 " + eng.State.CreditBalance);
            Kit.Text(g, ct, new RectangleF(creditChip.X + 25, creditChip.Y, 74, 26), Theme.F(8f), Color.White);
            RegHit(creditChip, "tray-credit", () => modal = "usage", "额度来源：" + eng.State.CreditMode + "（点击管理）");
            RegIntro(creditChip, "tray-credit", "coin", "额度与计费", "托盘 · Credit", "管理模型额度来源与预算上限，查看真实消耗与剩余额度。", "", "当前：" + eng.State.CreditMode + " · 余额 " + eng.State.CreditBalance, Theme.MetroAmber, "点击管理额度");

            // Clock & WiFi (Win7 tray)
            RectangleF wifiR = new RectangleF(creditChip.Right + 6, r.Y + 7, 24, 30);
            Gfx.Icon(g, "wifi", wifiR.X + 12, wifiR.Y + 15, 15, Color.White);
            RegHit(wifiR, "tray-wifi", () => Toast("本机网络正常 · 仅在你选择外部模型时发送模型请求"), "网络与隐私：模型请求只发往你选择的模型");
            RegIntro(wifiR, "tray-wifi", "wifi", "网络与隐私", "托盘 · 连接", "只在你选择外部模型时向所配置的端点发送请求；不收集、不上传任何凭据。", "", "本机网络连接正常", Theme.MetroTeal, "点击查看说明");
            RectangleF clockR = new RectangleF(wifiR.Right + 2, r.Y + 4, 74, 36);
            Kit.Text(g, DateTime.Now.ToString("HH:mm"), new RectangleF(clockR.X, clockR.Y, clockR.Width, 18), Theme.FL(10f, FontStyle.Bold), Color.White, StringAlignment.Center);
            Kit.Text(g, DateTime.Now.ToString("yyyy/M/d"), new RectangleF(clockR.X, clockR.Y + 16, clockR.Width, 16), Theme.FL(8f), Color.FromArgb(220, 236, 252), StringAlignment.Center);
            RegHit(clockR, "tray-clock", () => { showCalendar = !showCalendar; CloseOtherPopups(); showCalendar = true; }, "日期与时间（点击打开 Win7 日历与小时钟）", null, false);
            RegIntro(clockR, "tray-clock", "clock", "日期与时间", "托盘 · 时钟", "打开 Win7 风格日历与小时钟。", "", DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " · " + DateTime.Now.ToString("dddd", new System.Globalization.CultureInfo("zh-CN")), Theme.Accent, "点击打开日历");

            // Hidden input for start menu search (placed in overlay method)
        }

        private void DrawTrayPill(Graphics g, RectangleF r)
        {
            Kit.FillRR(g, r, 4, Hov(r) ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(36, 255, 255, 255));
            Kit.DrawRR(g, r, 4, Color.FromArgb(65, 255, 255, 255), 1f);
        }

        private void DrawTaskButtonGlass(Graphics g, RectangleF r, bool hover, bool active)
        {
            if (active)
            {
                Kit.FillGrad(g, r, 5, Color.FromArgb(92, 148, 222), Color.FromArgb(38, 88, 168));
                Kit.DrawRR(g, r, 5, Color.FromArgb(180, 220, 255), 1f);
                Kit.DrawRR(g, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 4, Color.FromArgb(110, 255, 255, 255), 1f);
                Kit.FillGrad(g, new RectangleF(r.X + 2, r.Y + 2, r.Width - 4, r.Height * 0.48f), 4, Color.FromArgb(70, 255, 255, 255), Color.FromArgb(8, 255, 255, 255));
                // Bottom warm glow bar like Win7 active task buttons
                Kit.FillGrad(g, new RectangleF(r.X + 12, r.Bottom - 7, r.Width - 24, 4), 2, Color.FromArgb(120, 160, 220, 255), Color.FromArgb(0, 160, 220, 255));
            }
            else if (hover)
            {
                Kit.FillGrad(g, r, 5, Color.FromArgb(78, 255, 255, 255), Color.FromArgb(44, 190, 225, 255));
                Kit.DrawRR(g, r, 5, Color.FromArgb(140, 255, 255, 255), 1f);
            }
            else
            {
                Kit.DrawRR(g, r, 5, Color.FromArgb(42, 255, 255, 255), 1f);
            }
        }

        // ---------------- Menu helpers ----------------
                public void OpenMenu(RectangleF anchor, List<MenuOption> items, string title = "")
        {
            menuTitle = title;
            menuScroll = 0;
            menuItems = items;
            float w = string.IsNullOrEmpty(title) ? 280 : 328;
            float totalH = items.Sum(i => i.Separator ? 10 : 30) + (string.IsNullOrEmpty(title) ? 20 : 44);
            float h = Math.Min(520, totalH);
            float x = anchor.X, y = anchor.Bottom + 3;
            if (y + h > Height - 46) y = Math.Max(74, anchor.Top - h - 4);
            if (x + w > Width - 8) x = Math.Max(8, Width - w - 8);
            if (x < 8) x = 8;
            menuRect = new RectangleF(x, y, w, h);
            showStart = false; showPalette = false; showTurnIsland = false; showNotifications = false;
        }

                private void HandleMenuMouse(MouseEventArgs e)
        {
            if (menuItems == null) return;
            if (!menuRect.Contains(e.Location))
            {
                menuItems = null; Invalidate(); return;
            }
            float y = menuRect.Y + (string.IsNullOrEmpty(menuTitle) ? 12 : 36) - menuScroll;
            foreach (MenuOption opt in menuItems)
            {
                float h = opt.Separator ? 10 : 30;
                RectangleF ir = new RectangleF(menuRect.X + 4, y, menuRect.Width - 8, h);
                if (!opt.Separator && ir.Contains(e.Location))
                {
                    if (opt.Disabled) return;
                    Action act = opt.Action;
                    menuItems = null;
                    try { act?.Invoke(); } catch (Exception ex) { Toast("菜单操作异常：" + ex.Message); }
                    Invalidate();
                    return;
                }
                y += h;
            }
        }

        private bool CloseRectsHovered()
        {
            return false;
        }

        private void OpenAppearanceMenu(RectangleF anchor)
        {
            OpenAppearanceMenuNew(anchor);
        }

        public void SetSkin(SkinMode skin)
        {
            Theme.Skin = skin;
            SaveUiPrefs();
            Toast("界面风格已切换为：" + (skin == SkinMode.AeroWarm ? "Aero 暖米白" : skin == SkinMode.AeroDark ? "Aero 暗夜玻璃" : "Metro 纯色磁贴"));
        }

        public void SetAccent(Color c, string name)
        {
            Theme.Accent = c; Theme.AccentName = name;
            SaveUiPrefs();
            Toast("强调色已更新为 " + name);
        }

        private void OpenSpaceMenu(RectangleF anchor)
        {
            OpenSpaceMenuNew(anchor);
        }

        private void SwitchSpace(SpaceInfo s)
        {
            SwitchSpaceHost(s);
        }

        // Methods referenced from other partials / placeholders resolved in partial files:
        private void DrawOverlays(Graphics g) { DrawOverlaysImpl(g); }
        private void HandleModalMouse(MouseEventArgs e) { HandleModalMouseImpl(e); }
        private bool HandleOverlayMouse(MouseEventArgs e) { return HandleOverlayMouseImpl(e); }
        private void SubmitModalDefault() { SubmitModalDefaultImpl(); }
        private void SubmitTileInput(string id, string txt) { SubmitTileInputImpl(id, txt); }
        private void PlaceModalBoxes() { PlaceModalBoxesImpl(); }

        public void OpenSessionContextMenu(Session s, RectangleF anchor) { OpenSessionContextMenuImpl(s, anchor); }
        public void OpenNewSessionModal() { OpenNewSessionModalImpl(); }
        public void SelectSessionInStage(string id) { SelectSessionInStageImpl(id); }
        public void FinishInstall(string agent) { FinishInstallImpl(agent); }
        public bool SlotRect(int i, out RectangleF r) { return SlotRectImpl(i, out r); }
        public string GetSlotScrollKey(int i) { return GetSlotScrollKeyImpl(i); }
        public List<PaletteEntry> GetFilteredPalette() { return GetFilteredPaletteImpl(); }

        private void FillEllipseSolid(Graphics g, float x, float y, float d, Color c) => Gfx.FillEllipse(g, x, y, d, d, c);
    

        private void DrawShellBody(Graphics g, RectangleF bodyRect)
        {
            SpaceInfo sp = eng.GetCurrentSpace();
            if (sp == null) return;
            SyncGroupsWithSpace(sp.Id);
            bool isNew = eng.State.InterfaceMode != "Classic";
            lastCenterRect = new RectangleF(0, bodyRect.Y, 400, bodyRect.Height);

            if (isNew)
            {
                DrawLeftRail(g, bodyRect);
                if (!listCollapsed) DrawListColumn(g, new RectangleF(58, bodyRect.Y, listWidth, bodyRect.Height));
                float centerLeft = ListRightEdge;
                float centerRight = RightDockLeftEdge;
                RectangleF centerRect = new RectangleF(centerLeft, bodyRect.Y, Math.Max(180, centerRight - centerLeft), bodyRect.Height);
                lastCenterRect = centerRect;
                DrawPageStage(g, centerRect, sp);
                if (rightDock != "none")
                    DrawRightDock(g, new RectangleF(centerRight, bodyRect.Y, Math.Max(120, Width - 50 - centerRight), bodyRect.Height));
                DrawRightRail(g, new RectangleF(Width - 50, bodyRect.Y, 50, bodyRect.Height));
            }
            else
            {
                float sideW = listCollapsed ? 0 : Math.Max(230, Math.Min(380, listWidth));
                if (!listCollapsed) DrawClassicLeftSidebar(g, new RectangleF(0, bodyRect.Y, sideW, bodyRect.Height));
                float centerLeft = listCollapsed ? 0 : sideW;
                float centerRight = RightDockLeftEdge;
                RectangleF centerRect = new RectangleF(centerLeft, bodyRect.Y, Math.Max(180, centerRight - centerLeft), bodyRect.Height);
                lastCenterRect = centerRect;
                DrawPageStage(g, centerRect, sp);
                if (rightDock != "none")
                    DrawRightDock(g, new RectangleF(centerRight, bodyRect.Y, Math.Max(120, Width - 48 - centerRight), bodyRect.Height));
                DrawClassicToolStrip(g, new RectangleF(Width - 48, bodyRect.Y, 48, bodyRect.Height));
            }
        }

        private void DrawPageStage(Graphics g, RectangleF r, SpaceInfo sp)
        {
            if (page == "chats" && (!sp.HasChat || (eng.State.InterfaceMode == "Classic" && !sp.IsCollab)))
            {
                Kit.Paper(g, r);
                RectangleF card = new RectangleF(r.X + Math.Max(20, (r.Width - 560) / 2f), r.Y + Math.Max(30, (r.Height - 260) / 2f), Math.Min(560, r.Width - 40), 260);
                Kit.FillRR(g, card, 10, Theme.Panel);
                Kit.DrawRR(g, card, 10, Theme.Accent, 1.2f);
                Gfx.Icon(g, "lock", card.X + 34, card.Y + 36, 24, Theme.Accent);
                Kit.Text(g, sp.HasChat ? "经典界面只有协作空间才有 chat" : "当前空间没有聊天（Messages）", new RectangleF(card.X + 56, card.Y + 20, card.Width - 74, 34), Theme.F(12.5f, FontStyle.Bold), Theme.Ink);
                Kit.Text(g, sp.HasChat
                    ? "经典界面（Classic）仅在协作空间提供 chat 与 BTX Bot。当前空间「" + sp.Name + "」是非协作空间，会话依然可以在下方窗格中正常驾驶。\n你可以切回新版界面进入 Chats，或者把这个本机空间开启为协作空间。"
                    : "空间「" + sp.Name + "」是远端 SSH 空间，没有聊天与 Bot 对话。请在 Sessions 舞台直接驾驶会话。",
                    new RectangleF(card.X + 24, card.Y + 66, card.Width - 48, 92), Theme.F(9f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
                RectangleF b1 = new RectangleF(card.X + 24, card.Bottom - 56, 240, 36);
                Gfx.Button(g, b1, "切到新版界面进入 Chats", Theme.F(8.8f, FontStyle.Bold), "primary", Hov(b1), false);
                RegHit(b1, "stage-block-new", () => { SwitchInterface("New"); Navigate("chats"); });
                RectangleF b2 = new RectangleF(b1.Right + 12, card.Bottom - 56, 240, 36);
                Gfx.Button(g, b2, "返回 Sessions 驾驶会话", Theme.F(8.8f), "normal", Hov(b2), false);
                RegHit(b2, "stage-block-back", () => Navigate("sessions"));
                DrawPageEnterLattice(g, r);
                return;
            }

            switch (page)
            {
                case "sessions": DrawSessionsStage(g, r); break;
                case "chats": DrawChatsStage(g, r); break;
                case "items": DrawWorkItemsPage(g, r); break;
                case "library": DrawLibraryPage(g, r); break;
                case "workspaces": DrawWorkspacesPage(g, r); break;
                case "members": DrawMembersPage(g, r); break;
                case "automations": DrawAutomationsPage(g, r); break;
                case "getstarted": DrawGetStartedPage(g, r); break;
                default: DrawSessionsStage(g, r); break;
            }
            DrawPageEnterLattice(g, r);
        }

        // 页面切换入场：网格骨架向中线收缩并沉淀为格点（Lattice.Deconstruct）
        private void DrawPageEnterLattice(Graphics g, RectangleF r)
        {
            float pg = debugDeconstructOverride >= 0f ? debugDeconstructOverride : (Environment.TickCount - pageEnterTick) / 760f;
            if (pg > 0f && pg < 1f) Lattice.Deconstruct(g, r, pg, Theme.Accent);
        }

        private void DrawClassicLeftSidebar(Graphics g, RectangleF r)
        {
            Kit.FillRR(g, r, 0, Theme.Panel);
            Kit.Line(g, r.Right - 0.5f, r.Y, r.Right - 0.5f, r.Bottom, Theme.Border, 1f);
            RectangleF hdr = new RectangleF(r.X, r.Y, r.Width, 42);
            if (!Theme.Flat) Kit.FillGrad(g, hdr, 0, Theme.Dark ? Color.FromArgb(42, 47, 58) : Color.FromArgb(255, 255, 255), Theme.Dark ? Color.FromArgb(35, 40, 49) : Color.FromArgb(239, 236, 229));
            SpaceInfo sp = eng.GetCurrentSpace();
            Gfx.Icon(g, sp.IsCollab ? "members" : "home", hdr.X + 20, hdr.Y + 21, 18, Theme.Accent);
            Kit.Text(g, sp.Name + (page == "chats" ? " · Chats" : "  ·  经典界面"), new RectangleF(hdr.X + 38, hdr.Y, r.Width - 108, 42), Theme.F(9.8f, FontStyle.Bold), Theme.Ink);
            RectangleF foldB = new RectangleF(hdr.Right - 32, hdr.Y + 9, 24, 24);
            Gfx.Icon(g, "back", foldB.X + 12, foldB.Y + 12, 12, Theme.Sub);
            RegHit(foldB, "cl-fold", () => { listCollapsed = true; SaveUiPrefs(); }, "折叠侧边栏 (Ctrl+B)");
            RectangleF newSessB = new RectangleF(hdr.Right - 62, hdr.Y + 9, 26, 24);
            Gfx.Icon(g, "plus", newSessB.X + 13, newSessB.Y + 12, 13, Theme.Accent);
            RegHit(newSessB, "cl-new-sess", () => OpenNewSessionModal(), "新建会话 (Ctrl+Shift+N)");

            RectangleF view = new RectangleF(r.X + 4, hdr.Bottom + 4, r.Width - 8, r.Height - hdr.Height - 72);
            System.Drawing.Region oldClip = g.Clip;
            g.SetClip(view);
            float cy = view.Y + 2 - listScroll;

            // Classic Chats page in a collaboration space: left sidebar lists collaboration channels, NOT session tree
            if (page == "chats" && sp.IsCollab && sp.Kind != "SSH")
            {
                Kit.Text(g, "协作聊天频道 (Chats)", new RectangleF(view.X + 10, cy, view.Width - 20, 24), Theme.F(8.6f, FontStyle.Bold), Theme.Accent);
                cy += 28;
                var chList = eng.State.Channels.Where(c => string.IsNullOrEmpty(c.SpaceId) || c.SpaceId == sp.Id).ToList();
                foreach (Channel ch in chList)
                {
                    RectangleF cr = new RectangleF(view.X + 6, cy, view.Width - 12, 50);
                    bool on = selectedChannelId == ch.Id;
                    if (on) Kit.Win7Selection(g, cr, true); else if (Hov(cr)) Kit.Win7Selection(g, cr, false);
                    Color avCol = ch.Kind == "bot" ? Theme.Accent : (ch.Kind == "channel" ? Theme.MetroTeal : Theme.MetroPurple);
                    if (ch.Kind == "bot") Gfx.Mascot(g, new RectangleF(cr.X + 10, cr.Y + 9, 30, 29), "idle");
                    else Kit.Avatar(g, new RectangleF(cr.X + 10, cr.Y + 9, 30, 30), ch.Kind == "channel" ? "#" : ch.Name.Substring(0, 1), avCol, true);
                    Kit.Text(g, ch.Name, new RectangleF(cr.X + 48, cr.Y + 4, cr.Width - 56, 21), Theme.F(8.8f, on ? FontStyle.Bold : FontStyle.Regular), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
                    string prev = ch.LastPreview;
                    if (string.IsNullOrEmpty(prev) && ch.Messages.Count > 0) prev = ch.Messages[ch.Messages.Count - 1].Text;
                    if (string.IsNullOrEmpty(prev)) prev = ch.Desc;
                    Kit.Text(g, prev, new RectangleF(cr.X + 48, cr.Y + 25, cr.Width - 56, 21), Theme.F(7.3f), Theme.Sub, StringAlignment.Near, StringAlignment.Center, false, true);
                    string cid = ch.Id;
                    RegHit(cr, "classic-ch-" + cid, () => { selectedChannelId = cid; Navigate("chats"); }, "打开协作聊天：" + ch.Name + "（真实消息流）");
                    cy += 54;
                }
                Kit.Text(g, "提示：Classic 协作空间可自由在 Bot 协调器与成员频道间切换；切回本机个人空间时将自动收起聊天并回到 Sessions。", new RectangleF(view.X + 10, cy + 8, view.Width - 20, 64), Theme.F(7.4f), Theme.Sub, StringAlignment.Near, StringAlignment.Near, true);
                g.Clip = oldClip;
                RectangleF accC = new RectangleF(r.X + 8, r.Bottom - 58, r.Width - 16, 48);
                Kit.FillRR(g, accC, 6, Hov(accC) ? Theme.CardSoft : Theme.PanelAlt);
                Kit.DrawRR(g, accC, 6, Theme.Border, 1f);
                string nmC = string.IsNullOrEmpty(eng.State.ActiveMemberName) ? "你" : eng.State.ActiveMemberName;
                Kit.Avatar(g, new RectangleF(accC.X + 8, accC.Y + 8, 32, 32), nmC == "观察员访客" ? "观" : nmC.Substring(0, 1), Theme.MetroTeal, false);
                Kit.Text(g, nmC + "  ·  " + eng.CurrentMemberRole(), new RectangleF(accC.X + 48, accC.Y + 4, accC.Width - 84, 22), Theme.F(8.8f, FontStyle.Bold), Theme.Ink);
                Kit.Text(g, sp.Name + " · 协作空间", new RectangleF(accC.X + 48, accC.Y + 24, accC.Width - 84, 20), Theme.F(7.4f), Theme.Sub);
                RegHit(accC, "cl-account-card", () => OpenClassicAccountMenu(accC), "点击切换空间、身份或切回 New 界面");
                return;
            }

            // 分组：等你处理 / 已置顶 / 工作区
            List<Session> vis = eng.VisibleSessions().Where(s => !s.Archived).ToList();
            List<Session> waiting = vis.Where(s => s.State == "NeedsYou").ToList();
            List<Session> pinned = vis.Where(s => s.IsPinned && s.State != "NeedsYou").ToList();
            List<Session> rest = vis.Where(s => !s.IsPinned && s.State != "NeedsYou").ToList();

            Kit.Text(g, "等你处理  (" + waiting.Count + ")", new RectangleF(view.X + 8, cy, view.Width - 16, 24), Theme.F(8.4f, FontStyle.Bold), waiting.Count > 0 ? Color.FromArgb(198, 108, 10) : Theme.Dim);
            cy += 25;
            foreach (Session s in waiting) { DrawClassicSideSessionRow(g, s, view, ref cy); }

            Kit.Text(g, "已置顶  (" + pinned.Count + ")", new RectangleF(view.X + 8, cy + 6, view.Width - 16, 24), Theme.F(8.4f, FontStyle.Bold), Theme.Dim);
            cy += 31;
            foreach (Session s in pinned) { DrawClassicSideSessionRow(g, s, view, ref cy); }

            Kit.Text(g, "工作区（按文件夹）", new RectangleF(view.X + 8, cy + 6, view.Width - 16, 24), Theme.F(8.4f, FontStyle.Bold), Theme.Dim);
            cy += 31;
            foreach (var grp in rest.GroupBy(s => s.WorkspaceName).ToList())
            {
                Gfx.Icon(g, "folder", view.X + 18, cy + 12, 13, Color.FromArgb(224, 164, 44));
                Kit.Text(g, grp.Key, new RectangleF(view.X + 28, cy, view.Width - 36, 24), Theme.F(8.2f, FontStyle.Bold), Theme.Sub);
                cy += 25;
                foreach (Session s in grp.ToList()) { DrawClassicSideSessionRow(g, s, view, ref cy); }
            }
            float maxSc = Math.Max(0, cy - view.Y - view.Height);
            listScroll = Math.Max(0, Math.Min(listScroll, maxSc));
            g.Clip = oldClip;

            // 左下账号卡（Classic 特有）
            RectangleF acc = new RectangleF(r.X + 8, r.Bottom - 58, r.Width - 16, 48);
            Kit.FillRR(g, acc, 6, Hov(acc) ? Theme.CardSoft : Theme.PanelAlt);
            Kit.DrawRR(g, acc, 6, Theme.Border, 1f);
            string nm = string.IsNullOrEmpty(eng.State.ActiveMemberName) ? "你" : eng.State.ActiveMemberName;
            Kit.Avatar(g, new RectangleF(acc.X + 8, acc.Y + 8, 32, 32), nm == "观察员访客" ? "观" : nm.Substring(0, 1), Theme.MetroTeal, false);
            Kit.Text(g, nm + "  ·  " + eng.CurrentMemberRole(), new RectangleF(acc.X + 48, acc.Y + 4, acc.Width - 84, 22), Theme.F(8.8f, FontStyle.Bold), Theme.Ink);
            Kit.Text(g, sp.Name + " · " + (sp.IsCollab ? "协作空间" : "个人空间"), new RectangleF(acc.X + 48, acc.Y + 24, acc.Width - 84, 20), Theme.F(7.4f), Theme.Sub);
            Gfx.Icon(g, "chevD", acc.Right - 18, acc.Y + 24, 10, Theme.Dim);
            RegHit(acc, "cl-account-card", () => OpenClassicAccountMenu(acc), "点击切换空间、身份（体验锁与权限规则）或切回 New 界面");
        }

        private void DrawClassicSideSessionRow(Graphics g, Session s, RectangleF view, ref float cy)
        {
            RectangleF row = new RectangleF(view.X + 6, cy, view.Width - 10, 34);
            if (row.Bottom > view.Y - 10 && row.Top < view.Bottom + 10)
            {
                string sid = s.Id;
                bool sel = CurGroup.GetIdAt(CurGroup.FocusedSlot) == sid;
                if (sel) Kit.Win7Selection(g, row, false);
                else if (Hov(row)) Kit.Win7Selection(g, row, true);
                bool lockedByOther = s.ActiveDriver != "" && s.ActiveDriver != eng.State.ActiveMemberName;
                Color sc = Theme.StateColor(s.State);
                using (SolidBrush sb = new SolidBrush(sc)) g.FillEllipse(sb, row.X + 8, row.Y + 13, 8, 8);
                Kit.Text(g, s.Title, new RectangleF(row.X + 22, row.Y, row.Width - 86, 34), Theme.F(8.2f, s.State == "NeedsYou" ? FontStyle.Bold : FontStyle.Regular), Theme.Ink, StringAlignment.Near, StringAlignment.Center, false, true);
                if (lockedByOther) Gfx.Icon(g, "lock", row.Right - 40, row.Y + 17, 11, Theme.MetroAmber);
                else if (s.IsPinned) Gfx.Icon(g, "pin", row.Right - 40, row.Y + 17, 11, Theme.Dim);
                Kit.Text(g, s.Kind == "terminal" ? "终端" : (s.Agent.Contains("Codex") ? "Codex" : "Claude"), new RectangleF(row.Right - 62, row.Y, 56, 34), Theme.F(7f), Theme.Dim, StringAlignment.Far);
                RegHit(row, "cls-row-" + sid, () => SelectSessionInStage(sid), s.Title + " · " + s.WorkspaceName, () => OpenSessionContextMenu(s, row));
            }
            cy += 35;
        }

        private void DrawClassicToolStrip(Graphics g, RectangleF r)
        {
            if (!Theme.Flat) Kit.FillGrad(g, r, 0, Theme.Dark ? Color.FromArgb(34, 38, 48) : Color.FromArgb(244, 248, 253), Theme.Dark ? Color.FromArgb(26, 30, 40) : Color.FromArgb(226, 235, 247));
            Kit.Line(g, r.X, r.Y, r.X, r.Bottom, Theme.Border, 1f);
            SpaceInfo sp = eng.GetCurrentSpace();

            float y = r.Y + 12;
            // 1) Chat（经典界面仅协作空间有 chat）
            bool canChat = CoreLogic.IsBotSharedChatAvailable(sp, "Classic");
            RectangleF chR = new RectangleF(r.X + 5, y, 38, 40);
            bool chOn = page == "chats";
            DrawRightRailBtnBg(g, chR, chOn);
            Gfx.Icon(g, "chat", chR.X + 19, chR.Y + 18, 19, chOn ? Color.White : (canChat ? Theme.Sub : Theme.Dim));
            if (!canChat) Gfx.Icon(g, "lock", chR.X + 29, chR.Y + 29, 10, Theme.MetroAmber);
            Kit.Text(g, "Chat", new RectangleF(chR.X, chR.Bottom - 12, chR.Width, 12), Theme.F(7f), chOn ? Color.White : Theme.Sub, StringAlignment.Center);
            RegHit(chR, "cts-chat", () =>
            {
                if (page == "chats" && canChat) Navigate("sessions");
                else TryOpenChatRespectingRules("page");
            }, canChat ? "Chat · 打开经典聊天窗口（对应新版 Chats）" : "Chat（经典界面只有协作空间才有 chat：点击查看规则说明）");
            y += 46;

            // 2) Follow-ups（跟随/待办工作项 → 右侧工作项伴随栏）
            RectangleF fuR = new RectangleF(r.X + 5, y, 38, 40);
            bool fuOn = rightDock == "items" || (rightDock == "bot" && botDockTab == 1);
            DrawRightRailBtnBg(g, fuR, fuOn);
            Gfx.Icon(g, "bell", fuR.X + 19, fuR.Y + 18, 18, fuOn ? Color.White : Theme.Sub);
            Kit.Text(g, "待办", new RectangleF(fuR.X, fuR.Bottom - 12, fuR.Width, 12), Theme.F(7.2f, FontStyle.Bold), fuOn ? Color.White : Theme.Sub, StringAlignment.Center);
            int needCnt = eng.VisibleWorkItems().Count(w => w.State == "NeedsYou" && !w.Archived);
            if (needCnt > 0)
            {
                Kit.FillRR(g, new RectangleF(fuR.Right - 13, fuR.Y + 1, 15, 15), 7, Color.FromArgb(228, 78, 58));
                Kit.Text(g, Math.Min(9, needCnt).ToString(), new RectangleF(fuR.Right - 13, fuR.Y + 1, 15, 15), Theme.FL(7f, FontStyle.Bold), Color.White, StringAlignment.Center);
            }
            RegHit(fuR, "cts-followups", () =>
            {
                if (rightDock == "items" || (rightDock == "bot" && botDockTab == 1)) rightDock = "none";
                else { rightDock = "items"; pageScroll = 0; }
            }, "Follow-ups · 在右侧展开助手工作项与待跟进面板");
            y += 46;

            // 3) 管理助手
            DrawClassicStripItem(g, ref y, "members", "助手", "members", () => Navigate(page == "members" ? "sessions" : "members"), "管理助手与成员（Members）");
            // 4) 文件 / Git / 终端
            DrawClassicStripItem(g, ref y, "git", "文件", "workspaces", () => Navigate(page == "workspaces" ? "sessions" : "workspaces"), "工作区文件、Git 与终端（Workspaces）");
            // 5) 定时任务
            DrawClassicStripItem(g, ref y, "clock", "定时", "automations", () => Navigate(page == "automations" ? "sessions" : "automations"), "定时任务（Automations）");
            // 6) 工作项
            DrawClassicStripItem(g, ref y, "items", "工作项", "items", () => Navigate(page == "items" ? "sessions" : "items"), "工作项列表（Items）");
            // 终端快捷入口：直接在舞台打开真实 cmd 终端格
            RectangleF termR = new RectangleF(r.X + 5, y, 38, 40);
            DrawRightRailBtnBg(g, termR, false);
            Gfx.Icon(g, "terminal", termR.X + 19, termR.Y + 18, 18, Theme.Sub);
            Kit.Text(g, "终端", new RectangleF(termR.X, termR.Bottom - 12, termR.Width, 12), Theme.F(7f), Theme.Sub, StringAlignment.Center);
            RegHit(termR, "cts-terminal", () =>
            {
                Session ts = eng.CreateTerminalSession("终端 · " + new DirectoryInfo(string.IsNullOrEmpty(eng.ActiveFolder) ? SeedData.DefaultWorkspacePath() : eng.ActiveFolder).Name);
                SelectSessionInStage(ts.Id);
                Toast("已在舞台打开真实本机 CMD 终端窗格（可直接输入系统命令）。");
            }, "在舞台窗格打开真实本机 CMD 终端");
            y += 46;

            float baseY = r.Bottom - 12 - 4 * 42;
            Kit.Line(g, r.X + 9, baseY - 9, r.Right - 9, baseY - 9, Theme.Dark ? Color.FromArgb(70, 90, 120) : Color.FromArgb(204, 218, 236), 1f);
            DrawRightUtil(g, new RectangleF(r.X + 6, baseY, 36, 34), "coin", "Credit · 额度与用量（切换 New/Classic 不改变额度源）", () => { rightDock = rightDock == "credit" ? "none" : "credit"; }, 0, rightDock == "credit");
            DrawRightUtil(g, new RectangleF(r.X + 6, baseY + 42, 36, 34), "bell", "Notifications · 通知中心（点击跳转对应会话）", () => { bool want = !showNotifications; CloseTransient(); showNotifications = want; }, eng.Notices.Count(n => !n.Read), showNotifications);
            DrawRightUtil(g, new RectangleF(r.X + 6, baseY + 84, 36, 34), "brush", "Appearance · 外观（首项可切回 New 界面，支持 Ctrl+Shift+I）", () => OpenAppearanceMenuNew(new RectangleF(r.X - 218, baseY + 60, 210, 34)), 0, false);
            DrawRightUtil(g, new RectangleF(r.X + 6, baseY + 126, 36, 34), "feedback", "Feedback · 提交产品反馈（保存真实反馈文件）", () => { CloseTransient(); modal = "feedback"; }, 0, modal == "feedback");
        }

        private void DrawClassicStripItem(Graphics g, ref float y, string icon, string label, string targetPage, Action click, string tip)
        {
            RectangleF ir = new RectangleF(Width - 43, y, 38, 40);
            bool on = page == targetPage;
            DrawRightRailBtnBg(g, ir, on);
            Gfx.Icon(g, icon, ir.X + 19, ir.Y + 17, 18, on ? Color.White : Theme.Sub);
            Kit.Text(g, label, new RectangleF(ir.X, ir.Bottom - 13, ir.Width, 13), Theme.F(7f), on ? Color.White : Theme.Sub, StringAlignment.Center);
            RegHit(ir, "cts-" + targetPage, click, tip);
            y += 46;
        }
    }
}
