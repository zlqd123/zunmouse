using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MouseKeyboardClicker
{
    public partial class Form1 : Form
    {
        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern bool MessageBeep(uint uType);

        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint KEYEVENTF_KEYDOWN = 0x0000;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MB_ICONASTERISK = 0x00000040;

        private const int HOTKEY_BASE = 100;
        private const int HOTKEY_EMERGENCY = 99;
        private static readonly string CONFIG_FILE = Path.Combine(Application.StartupPath, "KeyForge.cfg");

        [Flags]
        private enum ModifierKey
        {
            None = 0,
            Alt = 0x0001,
            Ctrl = 0x0002,
            Shift = 0x0004
        }

        private class KeyControlData
        {
            public Button? BtnControl { get; set; }
            public Label? LblStatus { get; set; }
            public RadioButton? RbClick { get; set; }
            public RadioButton? RbPress { get; set; }
            public ComboBox? CbKey { get; set; }
            public NumericUpDown? NumFreq { get; set; }
            public Label? LblHotkeyHint { get; set; }
            public ComboBox? CmbHotkey { get; set; }
        }

        private class KeyAction
        {
            public string Name { get; set; } = "";
            public bool IsClickMode { get; set; } = true;
            public string KeyValue { get; set; } = "左键";
            public int Frequency { get; set; } = 10;
            public bool IsActive { get; set; } = false;
            public Thread? ClickThread { get; set; }
            public CancellationTokenSource? CancelToken { get; set; }
            public Keys Hotkey { get; set; } = Keys.None;
            public string HotkeyBase { get; set; } = "";
            public KeyControlData? Controls { get; set; }
        }

        private List<KeyAction> actions = new List<KeyAction>();
        private bool soundEnabled = true;
        private ModifierKey currentModifier = ModifierKey.Ctrl;
        private int currentModifierIndex = 1;

        private Label? lblMousePos;
        private Button? btnEmergencyStop;
        private Button? btnSaveConfig;
        private CheckBox? chkSound;
        private CheckBox? chkPauseHotkeys;
        private ComboBox? cbModifier;
        private Label? lblModifierHint;
        private System.Windows.Forms.Timer? mousePosTimer;
        private bool hotkeysEnabled = true;
    private Keys emergencyHotkey = Keys.F1;
    private ComboBox? cmbEmergencyHotkey;

        public Form1()
        {
            InitializeActions();
            InitializeComponent();
            this.Load += Form1_Load;
            this.FormClosing += Form1_FormClosing;
        }

        private void InitializeActions()
        {
            actions.Add(new KeyAction { Name = "按键1", Hotkey = Keys.F6, HotkeyBase = "F6" });
            actions.Add(new KeyAction { Name = "按键2", Hotkey = Keys.F7, HotkeyBase = "F7" });
            actions.Add(new KeyAction { Name = "按键3", Hotkey = Keys.F8, HotkeyBase = "F8" });
            actions.Add(new KeyAction { Name = "按键4", Hotkey = Keys.F9, HotkeyBase = "F9" });
            actions.Add(new KeyAction { Name = "按键5", Hotkey = Keys.F10, HotkeyBase = "F10" });
        }

        private void SaveConfig()
        {
            try
            {
                List<string> parts = new List<string>();
                parts.Add(currentModifierIndex.ToString());
                parts.Add(soundEnabled ? "1" : "0");
                parts.Add(hotkeysEnabled ? "1" : "0");
                parts.Add(emergencyHotkey.ToString());

                foreach (var action in actions)
                {
                    parts.Add(action.HotkeyBase);
                    parts.Add(action.IsClickMode ? "1" : "0");
                    parts.Add(action.KeyValue);
                    parts.Add(action.Frequency.ToString());
                }

                string data = string.Join("|", parts);
                File.WriteAllText(CONFIG_FILE, data);
            }
            catch (Exception ex)
            {
            }
        }

        private void LoadConfig()
        {
            try
            {
                if (File.Exists(CONFIG_FILE))
                {
                    string data = File.ReadAllText(CONFIG_FILE);
                    string[] parts = data.Split('|');

                    // 最新格式: 4 globals + 5*4 actions = 24 parts
                    // 旧格式: 3 globals + 5*3 actions = 18 parts
                    // 最旧格式: 2 globals + 5*3 actions = 17 parts
                    bool isLatestFormat = parts.Length >= 24;
                    bool isNewFormat = parts.Length >= 18 && !isLatestFormat;
                    bool isOldFormat = parts.Length >= 17 && !isNewFormat && !isLatestFormat;

                    if (isLatestFormat || isNewFormat || isOldFormat)
                    {
                        currentModifierIndex = int.Parse(parts[0]);
                        soundEnabled = parts[1] == "1";
                        hotkeysEnabled = isNewFormat || isLatestFormat ? parts[2] == "1" : true;

                        currentModifier = currentModifierIndex switch
                        {
                            0 => ModifierKey.None,
                            1 => ModifierKey.Ctrl,
                            2 => ModifierKey.Alt,
                            3 => ModifierKey.Shift,
                            4 => ModifierKey.Ctrl | ModifierKey.Alt,
                            5 => ModifierKey.Ctrl | ModifierKey.Shift,
                            6 => ModifierKey.Alt | ModifierKey.Shift,
                            7 => ModifierKey.Ctrl | ModifierKey.Alt | ModifierKey.Shift,
                            _ => ModifierKey.Ctrl
                        };

                        if (isLatestFormat)
                        {
                            emergencyHotkey = Enum.TryParse<Keys>(parts[3], out var ek) ? ek : Keys.F1;
                            int idx = 4;
                            for (int i = 0; i < actions.Count && idx + 3 < parts.Length; i++)
                            {
                                actions[i].HotkeyBase = parts[idx];
                                actions[i].Hotkey = GetKeyboardKeyFromName(parts[idx]);
                                actions[i].IsClickMode = parts[idx + 1] == "1";
                                actions[i].KeyValue = parts[idx + 2];
                                if (int.TryParse(parts[idx + 3], out int freq) && freq >= 1)
                                    actions[i].Frequency = freq;
                                idx += 4;
                            }
                        }
                        else
                        {
                            int idx = isNewFormat ? 3 : 2;
                            for (int i = 0; i < actions.Count && idx + 2 < parts.Length; i++)
                            {
                                actions[i].IsClickMode = parts[idx] == "1";
                                actions[i].KeyValue = parts[idx + 1];
                                if (int.TryParse(parts[idx + 2], out int freq) && freq >= 1)
                                    actions[i].Frequency = freq;
                                idx += 3;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
            }
        }

        private void ApplyConfigToUI()
        {
            if (chkSound != null)
                chkSound.Checked = soundEnabled;
            if (chkPauseHotkeys != null)
                chkPauseHotkeys.Checked = !hotkeysEnabled;
            if (cbModifier != null)
                cbModifier.SelectedIndex = currentModifierIndex;
            if (cmbEmergencyHotkey != null)
                cmbEmergencyHotkey.SelectedItem = emergencyHotkey.ToString();

            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                var controls = action.Controls;
                if (controls != null)
                {
                    if (controls.RbClick != null)
                        controls.RbClick.Checked = action.IsClickMode;
                    if (controls.RbPress != null)
                        controls.RbPress.Checked = !action.IsClickMode;
                    if (controls.CbKey != null)
                        controls.CbKey.SelectedItem = action.KeyValue;
                    if (controls.NumFreq != null)
                        controls.NumFreq.Value = Math.Clamp(action.Frequency, (int)controls.NumFreq.Minimum, (int)controls.NumFreq.Maximum);
                    if (controls.CmbHotkey != null)
                        controls.CmbHotkey.SelectedItem = action.HotkeyBase;
                }
            }

            UpdateModifierHint();
        }

        private void InitializeComponent()
        {
            this.Size = new Size(780, 780);
            this.Text = "KeyForge - 多按键连点/长按器";
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;

            int yPos = 15;

            lblMousePos = new Label
            {
                Text = "当前鼠标坐标: (0, 0)",
                Location = new Point(20, yPos),
                Size = new Size(350, 28),
                Font = new Font("微软雅黑", 12, FontStyle.Bold),
                ForeColor = Color.Blue
            };
            this.Controls.Add(lblMousePos);
            yPos += 35;

            var gbGlobal = new GroupBox
            {
                Text = "全局设置",
                Location = new Point(20, yPos),
                Size = new Size(730, 85),
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };

            chkSound = new CheckBox
            {
                Text = "启用操作音效",
                Location = new Point(20, 22),
                Size = new Size(130, 26),
                Checked = soundEnabled,
                Font = new Font("微软雅黑", 10)
            };
            chkSound.CheckedChanged += (s, e) =>
            {
                soundEnabled = chkSound.Checked;
                SaveConfig();
            };

            chkPauseHotkeys = new CheckBox
            {
                Text = "暂停热键(游戏模式)",
                Location = new Point(160, 22),
                Size = new Size(160, 26),
                Checked = false,
                Font = new Font("微软雅黑", 10),
                ForeColor = Color.DarkRed
            };
            chkPauseHotkeys.CheckedChanged += (s, e) =>
            {
                hotkeysEnabled = !chkPauseHotkeys.Checked;
                if (hotkeysEnabled)
                    RegisterHotkeys();
                else
                    UnregisterHotkeys();
                SaveConfig();
            };

            lblModifierHint = new Label
            {
                Text = "",
                Location = new Point(160, 24),
                Size = new Size(400, 26),
                Font = new Font("微软雅黑", 10),
                ForeColor = Color.DarkBlue
            };
            UpdateModifierHint();

            Label lblModifier = new Label
            {
                Text = "修饰键:",
                Location = new Point(20, 52),
                Size = new Size(65, 26),
                Font = new Font("微软雅黑", 10)
            };
            cbModifier = new ComboBox
            {
                Location = new Point(85, 50),
                Size = new Size(110, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("微软雅黑", 10)
            };
            cbModifier.Items.AddRange(new object[] { "无", "Ctrl", "Alt", "Shift", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift", "Ctrl+Alt+Shift" });
            cbModifier.SelectedIndex = currentModifierIndex;
            cbModifier.SelectedIndexChanged += ModifierChanged;

            btnSaveConfig = new Button
            {
                Text = "保存配置",
                Location = new Point(350, 48),
                Size = new Size(80, 30),
                BackColor = Color.LightBlue,
                Font = new Font("微软雅黑", 9, FontStyle.Bold)
            };
            btnSaveConfig.Click += (s, e) => SaveConfig();

            Label lblEmgHotkey = new Label
            {
                Text = "紧急热键:",
                Location = new Point(205, 52),
                Size = new Size(65, 26),
                Font = new Font("微软雅黑", 9)
            };

            cmbEmergencyHotkey = new ComboBox
            {
                Location = new Point(270, 50),
                Size = new Size(70, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("微软雅黑", 9)
            };
            foreach (var item in GetHotkeyItems())
                cmbEmergencyHotkey.Items.Add(item);
            cmbEmergencyHotkey.SelectedItem = emergencyHotkey.ToString();
            cmbEmergencyHotkey.SelectedIndexChanged += (s, e) =>
            {
                string selected = cmbEmergencyHotkey.SelectedItem?.ToString() ?? "F1";
                if (!selected.StartsWith("━━━"))
                {
                    emergencyHotkey = GetKeyboardKeyFromName(selected);
                    if (this.IsHandleCreated && hotkeysEnabled)
                    {
                        UnregisterHotKey(this.Handle, HOTKEY_EMERGENCY);
                        if (!RegisterHotKey(this.Handle, HOTKEY_EMERGENCY, GetModifierValue(), (uint)emergencyHotkey))
                        {
                            Thread.Sleep(100);
                            RegisterHotKey(this.Handle, HOTKEY_EMERGENCY, GetModifierValue(), (uint)emergencyHotkey);
                        }
                    }
                    UpdateModifierHint();
                    SaveConfig();
                }
            };

            btnEmergencyStop = new Button
            {
                Text = "停止所有",
                Location = new Point(490, 48),
                Size = new Size(80, 30),
                BackColor = Color.LightCoral,
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };
            btnEmergencyStop.Click += BtnEmergencyStop_Click;

            gbGlobal.Controls.Add(chkSound);
            gbGlobal.Controls.Add(chkPauseHotkeys);
            gbGlobal.Controls.Add(lblModifierHint);
            gbGlobal.Controls.Add(lblModifier);
            gbGlobal.Controls.Add(cbModifier);
            gbGlobal.Controls.Add(lblEmgHotkey);
            gbGlobal.Controls.Add(cmbEmergencyHotkey);
            gbGlobal.Controls.Add(btnSaveConfig);
            gbGlobal.Controls.Add(btnEmergencyStop);
            this.Controls.Add(gbGlobal);
            yPos += 95;

            for (int i = 0; i < actions.Count; i++)
            {
                var panel = CreateKeyPanel(actions[i]);
                panel.Location = new Point(20, yPos);
                this.Controls.Add(panel);
                yPos += panel.Height + 6;
            }

            mousePosTimer = new System.Windows.Forms.Timer();
            mousePosTimer.Interval = 50;
            mousePosTimer.Tick += MousePosTimer_Tick;
        }

        private void ModifierChanged(object? sender, EventArgs e)
        {
            if (cbModifier == null) return;
            
            currentModifierIndex = cbModifier.SelectedIndex;
            currentModifier = currentModifierIndex switch
            {
                0 => ModifierKey.None,
                1 => ModifierKey.Ctrl,
                2 => ModifierKey.Alt,
                3 => ModifierKey.Shift,
                4 => ModifierKey.Ctrl | ModifierKey.Alt,
                5 => ModifierKey.Ctrl | ModifierKey.Shift,
                6 => ModifierKey.Alt | ModifierKey.Shift,
                7 => ModifierKey.Ctrl | ModifierKey.Alt | ModifierKey.Shift,
                _ => ModifierKey.Ctrl
            };
            
            UpdateModifierHint();
            SaveConfig();
            
            foreach (var action in actions)
            {
                if (action.Controls?.LblHotkeyHint != null)
                {
                    action.Controls.LblHotkeyHint.Text = GetHotkeyDisplay(action.HotkeyBase);
                }
            }
            
            if (this.IsHandleCreated && hotkeysEnabled)
            {
                UnregisterHotkeys();
                RegisterHotkeys();
            }
        }

        private void UpdateModifierHint()
        {
            if (lblModifierHint == null) return;

            string modifierText = GetModifierText();
            string emgKey = emergencyHotkey.ToString();
            string actionKeys = string.Join("/", actions.Select(a => a.HotkeyBase));
            string displayText;
            if (string.IsNullOrEmpty(modifierText))
            {
                displayText = $"热键: {actionKeys}  |  停止所有: {emgKey}";
            }
            else
            {
                displayText = $"热键: {modifierText}+{actionKeys}  |停止所有: {modifierText}+{emgKey}";
            }
            lblModifierHint.Text = displayText;
        }

        private string GetModifierText()
        {
            if (currentModifier == ModifierKey.None) return "";
            string text = "";
            if ((currentModifier & ModifierKey.Ctrl) != 0) text += "Ctrl+";
            if ((currentModifier & ModifierKey.Alt) != 0) text += "Alt+";
            if ((currentModifier & ModifierKey.Shift) != 0) text += "Shift+";
            return text.TrimEnd('+');
        }

        private string GetHotkeyDisplay(string baseKey)
        {
            string modifierText = GetModifierText();
            if (string.IsNullOrEmpty(modifierText))
                return baseKey;
            return $"{modifierText}+{baseKey}";
        }

        private uint GetModifierValue()
        {
            return (uint)currentModifier;
        }

        private static string[] GetHotkeyItems()
        {
            var items = new List<string>();
            items.Add("━━━ 功能键 ━━━");
            for (int i = 1; i <= 12; i++)
                items.Add($"F{i}");
            items.Add("━━━ 字母 ━━━");
            for (char c = 'A'; c <= 'Z'; c++)
                items.Add(c.ToString());
            items.Add("━━━ 数字 ━━━");
            for (int i = 0; i <= 9; i++)
                items.Add(i.ToString());
            items.Add("━━━ 方向键 ━━━");
            items.Add("Left"); items.Add("Right");
            items.Add("Up"); items.Add("Down");
            return items.ToArray();
        }

        private GroupBox CreateKeyPanel(KeyAction action)
        {
            var panel = new GroupBox
            {
                Text = action.Name,
                Size = new Size(730, 70),
                BackColor = Color.WhiteSmoke,
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };

            int x = 12;
            int y = 24;
            
            var controls = new KeyControlData();

            controls.RbClick = new RadioButton
            {
                Text = "连点",
                Location = new Point(x, y),
                Size = new Size(60, 28),
                Checked = action.IsClickMode,
                Appearance = Appearance.Button,
                FlatStyle = FlatStyle.Flat,
                BackColor = action.IsClickMode ? Color.LightGreen : Color.WhiteSmoke,
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };
            controls.RbPress = new RadioButton
            {
                Text = "长按",
                Location = new Point(x + 68, y),
                Size = new Size(60, 28),
                Checked = !action.IsClickMode,
                Appearance = Appearance.Button,
                FlatStyle = FlatStyle.Flat,
                BackColor = !action.IsClickMode ? Color.LightGreen : Color.WhiteSmoke,
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };
            
            controls.RbClick.CheckedChanged += (s, e) =>
            {
                if (controls.RbClick.Checked)
                {
                    action.IsClickMode = true;
                    controls.RbClick.BackColor = Color.LightGreen;
                    controls.RbPress.BackColor = Color.WhiteSmoke;
                    if (controls.NumFreq != null)
                        controls.NumFreq.Enabled = true;
                    SaveConfig();
                }
                if (action.IsActive) StopAction(action);
            };
            controls.RbPress.CheckedChanged += (s, e) =>
            {
                if (controls.RbPress.Checked)
                {
                    action.IsClickMode = false;
                    controls.RbPress.BackColor = Color.LightGreen;
                    controls.RbClick.BackColor = Color.WhiteSmoke;
                    if (controls.NumFreq != null)
                        controls.NumFreq.Enabled = false;
                    SaveConfig();
                }
                if (action.IsActive) StopAction(action);
            };
            
            panel.Controls.Add(controls.RbClick);
            panel.Controls.Add(controls.RbPress);

            controls.CbKey = new ComboBox
            {
                Location = new Point(x + 140, y - 2),
                Size = new Size(170, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("微软雅黑", 10)
            };
            
            controls.CbKey.Items.Add("━━━ 鼠标 ━━━");
            controls.CbKey.Items.Add("左键");
            controls.CbKey.Items.Add("右键");
            controls.CbKey.Items.Add("中键");
            controls.CbKey.Items.Add("━━━ 字母 ━━━");
            for (char c = 'A'; c <= 'Z'; c++)
                controls.CbKey.Items.Add(c.ToString());
            controls.CbKey.Items.Add("━━━ 数字 ━━━");
            for (int i = 0; i <= 9; i++)
                controls.CbKey.Items.Add(i.ToString());
            controls.CbKey.Items.Add("━━━ 符号 ━━━");
            controls.CbKey.Items.Add("Space"); controls.CbKey.Items.Add("Enter"); controls.CbKey.Items.Add("Tab");
            controls.CbKey.Items.Add("Backspace"); controls.CbKey.Items.Add("Escape");
            controls.CbKey.Items.Add("Minus"); controls.CbKey.Items.Add("Equals");
            controls.CbKey.Items.Add("LeftBracket"); controls.CbKey.Items.Add("RightBracket");
            controls.CbKey.Items.Add("Semicolon"); controls.CbKey.Items.Add("Quote");
            controls.CbKey.Items.Add("Comma"); controls.CbKey.Items.Add("Period");
            controls.CbKey.Items.Add("Slash"); controls.CbKey.Items.Add("Backslash");
            controls.CbKey.Items.Add("Tilde");
            controls.CbKey.Items.Add("━━━ 功能键 ━━━");
            for (int i = 1; i <= 12; i++)
                controls.CbKey.Items.Add($"F{i}");
            controls.CbKey.Items.Add("━━━ 方向键 ━━━");
            controls.CbKey.Items.Add("Left"); controls.CbKey.Items.Add("Right");
            controls.CbKey.Items.Add("Up"); controls.CbKey.Items.Add("Down");
            controls.CbKey.Items.Add("━━━ 编辑键 ━━━");
            controls.CbKey.Items.Add("Home"); controls.CbKey.Items.Add("End");
            controls.CbKey.Items.Add("PageUp"); controls.CbKey.Items.Add("PageDown");
            controls.CbKey.Items.Add("Insert"); controls.CbKey.Items.Add("Delete");
            controls.CbKey.Items.Add("━━━ 小键盘 ━━━");
            controls.CbKey.Items.Add("NumLock"); controls.CbKey.Items.Add("Divide");
            controls.CbKey.Items.Add("Multiply"); controls.CbKey.Items.Add("Subtract");
            controls.CbKey.Items.Add("Add"); controls.CbKey.Items.Add("Decimal");
            for (int i = 0; i <= 9; i++)
                controls.CbKey.Items.Add($"NumPad{i}");
            
            controls.CbKey.SelectedItem = action.KeyValue;
            controls.CbKey.SelectedIndexChanged += (s, e) => 
            {
                string selected = controls.CbKey.SelectedItem?.ToString() ?? "左键";
                if (!selected.StartsWith("━━━"))
                {
                    action.KeyValue = selected;
                    SaveConfig();
                }
                if (action.IsActive) StopAction(action);
            };
            panel.Controls.Add(controls.CbKey);

            controls.NumFreq = new NumericUpDown
            {
                Location = new Point(x + 320, y - 2),
                Size = new Size(65, 28),
                Minimum = 1,
                Maximum = 100,
                Value = action.Frequency,
                Enabled = action.IsClickMode,
                Font = new Font("微软雅黑", 10)
            };
            controls.NumFreq.ValueChanged += (s, e) => 
            { 
                action.Frequency = (int)controls.NumFreq.Value;
                SaveConfig();
            };
            Label lblFreq = new Label
            {
                Text = "次/秒",
                Location = new Point(x + 390, y),
                Size = new Size(45, 26),
                Font = new Font("微软雅黑", 10),
                TextAlign = ContentAlignment.MiddleLeft
            };
            panel.Controls.Add(controls.NumFreq);
            panel.Controls.Add(lblFreq);

            Label lblHotkey = new Label
            {
                Text = "热键:",
                Location = new Point(x + 445, y),
                Size = new Size(35, 26),
                Font = new Font("微软雅黑", 10),
                TextAlign = ContentAlignment.MiddleLeft
            };
            panel.Controls.Add(lblHotkey);

            controls.CmbHotkey = new ComboBox
            {
                Location = new Point(x + 480, y - 2),
                Size = new Size(55, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("微软雅黑", 9)
            };
            foreach (var item in GetHotkeyItems())
                controls.CmbHotkey.Items.Add(item);
            controls.CmbHotkey.SelectedItem = action.HotkeyBase;
            controls.CmbHotkey.SelectedIndexChanged += (s, e) =>
            {
                string selected = controls.CmbHotkey.SelectedItem?.ToString() ?? "";
                if (!selected.StartsWith("━━━"))
                {
                    action.HotkeyBase = selected;
                    action.Hotkey = GetKeyboardKeyFromName(selected);
                    if (this.IsHandleCreated && hotkeysEnabled)
                    {
                        int idx = actions.IndexOf(action);
                        UnregisterHotKey(this.Handle, HOTKEY_BASE + idx);
                        if (!RegisterHotKey(this.Handle, HOTKEY_BASE + idx, GetModifierValue(), (uint)action.Hotkey))
                        {
                            Thread.Sleep(100);
                            RegisterHotKey(this.Handle, HOTKEY_BASE + idx, GetModifierValue(), (uint)action.Hotkey);
                        }
                    }
                    UpdateModifierHint();
                    SaveConfig();
                }
            };
            panel.Controls.Add(controls.CmbHotkey);

            controls.LblStatus = new Label
            {
                Text = "● 空闲",
                Location = new Point(x + 545, y),
                Size = new Size(70, 26),
                ForeColor = Color.Green,
                Font = new Font("微软雅黑", 10, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft
            };
            panel.Controls.Add(controls.LblStatus);

            controls.BtnControl = new Button
            {
                Text = "启动",
                Location = new Point(x + 620, y - 3),
                Size = new Size(60, 32),
                BackColor = Color.LightGreen,
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };
            controls.BtnControl.Click += (s, e) => ToggleAction(action);
            panel.Controls.Add(controls.BtnControl);

            action.Controls = controls;
            
            return panel;
        }

        private bool IsMouseKey(string key)
        {
            return key == "左键" || key == "右键" || key == "中键";
        }

        private Keys GetMouseKeyFromName(string keyName)
        {
            return keyName == "右键" ? Keys.RButton : keyName == "中键" ? Keys.MButton : Keys.LButton;
        }

        private Keys GetKeyboardKeyFromName(string keyName)
        {
            return keyName switch
            {
                "Space" => Keys.Space,
                "Enter" => Keys.Enter,
                "Tab" => Keys.Tab,
                "Backspace" => Keys.Back,
                "Escape" => Keys.Escape,
                "Left" => Keys.Left,
                "Right" => Keys.Right,
                "Up" => Keys.Up,
                "Down" => Keys.Down,
                "Home" => Keys.Home,
                "End" => Keys.End,
                "PageUp" => Keys.PageUp,
                "PageDown" => Keys.PageDown,
                "Insert" => Keys.Insert,
                "Delete" => Keys.Delete,
                "Minus" => Keys.OemMinus,
                "Equals" => Keys.Oemplus,
                "LeftBracket" => Keys.OemOpenBrackets,
                "RightBracket" => Keys.OemCloseBrackets,
                "Semicolon" => Keys.OemSemicolon,
                "Quote" => Keys.OemQuotes,
                "Comma" => Keys.Oemcomma,
                "Period" => Keys.OemPeriod,
                "Slash" => Keys.OemQuestion,
                "Backslash" => Keys.OemBackslash,
                "Tilde" => Keys.Oemtilde,
                "NumLock" => Keys.NumLock,
                "Divide" => Keys.Divide,
                "Multiply" => Keys.Multiply,
                "Subtract" => Keys.Subtract,
                "Add" => Keys.Add,
                "Decimal" => Keys.Decimal,
                _ when keyName.StartsWith("NumPad") => 
                    keyName == "NumPad0" ? Keys.NumPad0 :
                    keyName == "NumPad1" ? Keys.NumPad1 :
                    keyName == "NumPad2" ? Keys.NumPad2 :
                    keyName == "NumPad3" ? Keys.NumPad3 :
                    keyName == "NumPad4" ? Keys.NumPad4 :
                    keyName == "NumPad5" ? Keys.NumPad5 :
                    keyName == "NumPad6" ? Keys.NumPad6 :
                    keyName == "NumPad7" ? Keys.NumPad7 :
                    keyName == "NumPad8" ? Keys.NumPad8 :
                    Keys.NumPad9,
                _ when keyName.StartsWith("F") && keyName.Length <= 3 => 
                    (Keys)Enum.Parse(typeof(Keys), keyName),
                _ when keyName.Length == 1 && char.IsDigit(keyName[0]) => 
                    (Keys)Enum.Parse(typeof(Keys), "D" + keyName),
                _ when keyName.Length == 1 && char.IsLetter(keyName[0]) => 
                    (Keys)Enum.Parse(typeof(Keys), keyName),
                _ => Keys.A
            };
        }

        private void PlaySound()
        {
            if (soundEnabled)
            {
                MessageBeep(MB_ICONASTERISK);
            }
        }

        private void PerformMouseDown(int button)
        {
            Keys mouseKey = GetMouseKeyFromName(button == 0 ? "左键" : button == 1 ? "右键" : "中键");
            if (mouseKey == Keys.LButton) mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            else if (mouseKey == Keys.RButton) mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, UIntPtr.Zero);
            else mouse_event(MOUSEEVENTF_MIDDLEDOWN, 0, 0, 0, UIntPtr.Zero);
        }

        private void PerformMouseUp(int button)
        {
            Keys mouseKey = GetMouseKeyFromName(button == 0 ? "左键" : button == 1 ? "右键" : "中键");
            if (mouseKey == Keys.LButton) mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
            else if (mouseKey == Keys.RButton) mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, UIntPtr.Zero);
            else mouse_event(MOUSEEVENTF_MIDDLEUP, 0, 0, 0, UIntPtr.Zero);
        }

        private void PerformKeyDown(Keys key) => keybd_event((byte)key, 0, KEYEVENTF_KEYDOWN, UIntPtr.Zero);
        private void PerformKeyUp(Keys key) => keybd_event((byte)key, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);

        private void StartAction(KeyAction action)
        {
            if (action.IsActive) return;
            
            action.CancelToken = new CancellationTokenSource();
            var token = action.CancelToken.Token;

            if (action.IsClickMode)
            {
                action.ClickThread = new Thread(() =>
                {
                    int interval = (int)(1000.0 / action.Frequency);
                    var stopwatch = new Stopwatch();

                    while (!token.IsCancellationRequested)
                    {
                        stopwatch.Restart();
                        try
                        {
                            bool currentIsMouse = IsMouseKey(action.KeyValue);
                            if (currentIsMouse)
                            {
                                int btn = action.KeyValue == "右键" ? 1 : action.KeyValue == "中键" ? 2 : 0;
                                PerformMouseDown(btn);
                                Thread.Sleep(5);
                                PerformMouseUp(btn);
                            }
                            else
                            {
                                Keys key = GetKeyboardKeyFromName(action.KeyValue);
                                PerformKeyDown(key);
                                Thread.Sleep(5);
                                PerformKeyUp(key);
                            }
                        }
                        catch { }

                        int elapsed = (int)stopwatch.ElapsedMilliseconds;
                        int sleepTime = interval - elapsed;
                        if (sleepTime > 0) Thread.Sleep(sleepTime);
                    }
                }) { IsBackground = true };
                action.ClickThread.Start();
            }
            else
            {
                if (IsMouseKey(action.KeyValue))
                {
                    int btn = action.KeyValue == "右键" ? 1 : action.KeyValue == "中键" ? 2 : 0;
                    PerformMouseDown(btn);
                }
                else
                {
                    PerformKeyDown(GetKeyboardKeyFromName(action.KeyValue));
                }
            }
            
            action.IsActive = true;
            if (action.Controls?.BtnControl != null)
            {
                action.Controls.BtnControl.Text = "停止";
                action.Controls.BtnControl.BackColor = Color.LightCoral;
            }
            if (action.Controls?.LblStatus != null)
            {
                action.Controls.LblStatus.Text = action.IsClickMode ? "● 连点中" : "● 长按中";
                action.Controls.LblStatus.ForeColor = Color.Red;
            }
            PlaySound();
        }

        private void StopAction(KeyAction action)
        {
            if (!action.IsActive) return;
            
            bool isMouse = IsMouseKey(action.KeyValue);
            
            if (action.IsClickMode)
            {
                action.CancelToken?.Cancel();
                action.ClickThread?.Join(500);
            }
            else
            {
                if (isMouse)
                {
                    int btn = action.KeyValue == "右键" ? 1 : action.KeyValue == "中键" ? 2 : 0;
                    PerformMouseUp(btn);
                }
                else
                {
                    PerformKeyUp(GetKeyboardKeyFromName(action.KeyValue));
                }
            }
            
            action.IsActive = false;
            action.CancelToken?.Dispose();
            
            if (action.Controls?.BtnControl != null)
            {
                action.Controls.BtnControl.Text = "启动";
                action.Controls.BtnControl.BackColor = Color.LightGreen;
            }
            if (action.Controls?.LblStatus != null)
            {
                action.Controls.LblStatus.Text = "● 空闲";
                action.Controls.LblStatus.ForeColor = Color.Green;
            }
            PlaySound();
        }

        private void ToggleAction(KeyAction action)
        {
            if (action.IsActive)
                StopAction(action);
            else
                StartAction(action);
        }

        private void EmergencyReleaseAll()
        {
            foreach (var action in actions)
            {
                if (action.IsActive)
                    StopAction(action);
            }
            mouse_event(MOUSEEVENTF_LEFTUP | MOUSEEVENTF_RIGHTUP | MOUSEEVENTF_MIDDLEUP, 0, 0, 0, UIntPtr.Zero);
            PlaySound();
        }

        private void BtnEmergencyStop_Click(object? sender, EventArgs e) => EmergencyReleaseAll();

        private void MousePosTimer_Tick(object? sender, EventArgs e)
        {
            if (lblMousePos != null)
            {
                Point pos = Cursor.Position;
                lblMousePos.Text = $"当前鼠标坐标: ({pos.X}, {pos.Y})";
            }
        }

        private void Form1_Load(object? sender, EventArgs e)
        {
            mousePosTimer?.Start();
            LoadConfig();
            ApplyConfigToUI();
            if (hotkeysEnabled)
                RegisterHotkeys();
        }

        private void Form1_FormClosing(object? sender, FormClosingEventArgs e)
        {
            EmergencyReleaseAll();
            UnregisterHotkeys();
            mousePosTimer?.Stop();
            SaveConfig();
        }

        private void RegisterHotkeys()
        {
            if (!hotkeysEnabled) return;
            
            uint modifier = GetModifierValue();
            
            if (!RegisterHotKey(this.Handle, HOTKEY_EMERGENCY, modifier, (uint)emergencyHotkey))
            {
                Thread.Sleep(100);
                RegisterHotKey(this.Handle, HOTKEY_EMERGENCY, modifier, (uint)emergencyHotkey);
            }
            
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                uint key = (uint)action.Hotkey;
                if (!RegisterHotKey(this.Handle, HOTKEY_BASE + i, modifier, key))
                {
                    Thread.Sleep(100);
                    RegisterHotKey(this.Handle, HOTKEY_BASE + i, modifier, key);
                }
            }
        }

        private void UnregisterHotkeys()
        {
            UnregisterHotKey(this.Handle, HOTKEY_EMERGENCY);
            for (int i = 0; i < actions.Count; i++)
            {
                UnregisterHotKey(this.Handle, HOTKEY_BASE + i);
            }
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            const int WM_HOTKEY = 0x0312;
            
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_EMERGENCY)
                {
                    EmergencyReleaseAll();
                }
                else if (id >= HOTKEY_BASE && id < HOTKEY_BASE + actions.Count)
                {
                    int idx = id - HOTKEY_BASE;
                    ToggleAction(actions[idx]);
                }
            }
        }
    }
}