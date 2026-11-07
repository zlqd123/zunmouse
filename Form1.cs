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
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern bool MessageBeep(uint uType);

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint msPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint msPeriod);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern int XInputGetState14(int dwUserIndex, ref XINPUT_STATE pState);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
        private static extern int XInputGetState9(int dwUserIndex, ref XINPUT_STATE pState);

        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_STATE
        {
            public uint dwPacketNumber;
            public XINPUT_GAMEPAD Gamepad;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_GAMEPAD
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        // ===== 键盘低级钩子(拦截并吞掉触发键, 防止穿透到游戏) =====
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public int vkCode;
            public int scanCode;
            public int flags;
            public int time;
            public IntPtr dwExtraInfo;
        }

        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const int LLKHF_UP = 0x80;

        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint MOUSEEVENTF_XDOWN = 0x0080;
        private const uint MOUSEEVENTF_XUP = 0x0100;

        // ===== SendInput 相关(替代已废弃的 mouse_event, 避免合成输入被系统合并/丢弃) =====
        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        // 让注入事件带上标记, 便于我们自己的钩子/轮询识别"这是我自己发的", 避免自反馈
        private static readonly IntPtr ZM_INJECT_TAG = new IntPtr(0x5A4D5A4D);

        private const uint KEYEVENTF_KEYDOWN = 0x0000;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MB_ICONASTERISK = 0x00000040;

        private const int VK_LBUTTON = 0x01;
        private const int VK_RBUTTON = 0x02;
        private const int VK_MBUTTON = 0x04;
        private const int VK_XBUTTON1 = 0x05;
        private const int VK_XBUTTON2 = 0x06;
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;

        // 自己注入的鼠标事件时间戳: 在被注入后的一小段时间内, 忽略该鼠标键的 "按下" 状态,
        // 防止 "输出键=触发键" 时连点事件把自己的触发检测反复翻转(自反馈)
        private const int SELF_INJECT_IGNORE_MS = 40;
        private static readonly long[] _lastInjectTick = new long[8];
        private static readonly object _injectTickLock = new object();

        private const int XINPUT_DEVICE_NOT_CONNECTED = 1167;
        private const int XINPUT_TRIGGER_THRESHOLD = 30;
        private const int XINPUT_THUMB_DEADZONE = 7849;

        private const int GAMEPAD_MODE_DETECT = 0;
        private const int GAMEPAD_MODE_XINPUT14 = 1;
        private const int GAMEPAD_MODE_XINPUT9 = 2;
        private const int GAMEPAD_MODE_NONE = 3;

        private static readonly string CONFIG_FILE = Path.Combine(Application.StartupPath, "KeyForge.cfg");
        private static readonly string DEBUG_LOG = Path.Combine(Path.GetTempPath(), "zmdebug.log");

        private static void DebugLog(string msg)
        {
            try
            {
                File.AppendAllText(DEBUG_LOG, $"{DateTime.Now:HH:mm:ss.fff}|{msg}{Environment.NewLine}");
            }
            catch (Exception)
            {
            }
        }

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
            public ComboBox? CmbTapTrigger { get; set; }
            public ComboBox? CmbHoldTrigger { get; set; }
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

            public string TapTriggerKey { get; set; } = "";   // 点按触发：按一下开始，再按一下停止
            public string HoldTriggerKey { get; set; } = "";  // 长按触发：按住运行，松开停止

            // 轮询线程专用状态（不与UI线程共享写）
            public bool TapDownLast;
            public bool HoldDownLast;
            public bool HoldOwnedByTrigger; // 动作由长按触发启动(仅UI线程访问)

            public KeyControlData? Controls { get; set; }
        }

        private List<KeyAction> actions = new List<KeyAction>();
        private bool soundEnabled = true;
        private ModifierKey currentModifier = ModifierKey.None;
        private int currentModifierIndex = 0;

        private Label? lblMousePos;
        private Label? lblTriggerHint;
        private Label? lblRunSummary;
        private Button? btnEmergencyStop;
        private Button? btnSaveConfig;
        private CheckBox? chkSound;
        private CheckBox? chkPauseHotkeys;
        private ComboBox? cbModifier;
        private ComboBox? cmbEmergencyHotkey;
        private System.Windows.Forms.Timer? mousePosTimer;
        private bool hotkeysEnabled = true;
        private string emergencyTriggerName = "F1";

        // 触发轮询引擎状态（仅轮询线程访问）
        private volatile bool pollKeepRunning;
        private Thread? pollThread;
        private bool emgDownLast;
        private int gamepadDllMode = GAMEPAD_MODE_DETECT;
        private readonly HashSet<string> gamepadPressed = new HashSet<string>(StringComparer.Ordinal);

        // ===== 键盘低级钩子状态(拦截并吞掉已配置的键盘触发/紧急键, 防止穿透到游戏) =====
        private IntPtr _keyboardHook = IntPtr.Zero;
        private LowLevelKeyboardProc? _keyboardHookProc;
        private HashSet<int> _monitoredKeyboardVks = new HashSet<int>();
        // 被钩子监视的键盘键的"按下"状态镜像: 因为按下时会被吞掉, 不能再用 GetAsyncKeyState 判断
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> _hookKeyState =
            new System.Collections.Concurrent.ConcurrentDictionary<int, bool>();

        // 手柄(XInput)按键表
        private static readonly (string Name, ushort Flag)[] GamepadButtonFlags = new (string, ushort)[]
        {
            ("手柄A",     0x1000),
            ("手柄B",     0x2000),
            ("手柄X",     0x4000),
            ("手柄Y",     0x8000),
            ("手柄LB",    0x0100),
            ("手柄RB",    0x0200),
            ("手柄Back",  0x0020),
            ("手柄Start", 0x0010),
            ("手柄LS",    0x0040),
            ("手柄RS",    0x0080),
            ("手柄十字上", 0x0001),
            ("手柄十字下", 0x0002),
            ("手柄十字左", 0x0004),
            ("手柄十字右", 0x0008)
        };

        private static readonly string[] GamepadSpecialKeys = new string[]
        {
            "手柄LT", "手柄RT",
            "手柄左摇杆上", "手柄左摇杆下", "手柄左摇杆左", "手柄左摇杆右",
            "手柄右摇杆上", "手柄右摇杆下", "手柄右摇杆左", "手柄右摇杆右"
        };

        private static readonly string[] TriggerKeyItems = BuildKeyList(true, true, true);
        private static readonly string[] EmergencyKeyItems = BuildKeyList(true, true, false);
        private static readonly string[] OutputKeyItems = BuildKeyList(true, false, false);

        public Form1()
        {
            InitializeActions();
            InitializeComponent();
            this.Load += Form1_Load;
            this.FormClosing += Form1_FormClosing;
        }

        private void InitializeActions()
        {
            actions.Add(new KeyAction { Name = "按键1", TapTriggerKey = "F6" });
            actions.Add(new KeyAction { Name = "按键2", TapTriggerKey = "F7" });
            actions.Add(new KeyAction { Name = "按键3", TapTriggerKey = "F8" });
            actions.Add(new KeyAction { Name = "按键4", TapTriggerKey = "F9" });
            actions.Add(new KeyAction { Name = "按键5", TapTriggerKey = "F10" });
            actions.Add(new KeyAction { Name = "按键6", TapTriggerKey = "F11" });
            actions.Add(new KeyAction { Name = "按键7", TapTriggerKey = "F12" });
            actions.Add(new KeyAction { Name = "按键8", TapTriggerKey = "F13" });
        }

        #region 配置读写

        private void SaveConfig()
        {
            try
            {
                // 格式: V4|音效|暂停触发|紧急触发名|修饰键索引| (点按触发热键|长按触发热键|模式|输出键|频率)*8
                List<string> parts = new List<string>
                {
                    "V4",
                    soundEnabled ? "1" : "0",
                    hotkeysEnabled ? "1" : "0",
                    emergencyTriggerName,
                    currentModifierIndex.ToString()
                };

                foreach (var action in actions)
                {
                    parts.Add(action.TapTriggerKey);
                    parts.Add(action.HoldTriggerKey);
                    parts.Add(action.IsClickMode ? "1" : "0");
                    parts.Add(action.KeyValue);
                    parts.Add(action.Frequency.ToString());
                }

                File.WriteAllText(CONFIG_FILE, string.Join("|", parts));
                RefreshMonitoredKeyboardVks(); // 触发键可能已变更, 同步钩子监视集合
            }
            catch (Exception ex)
            {
                string msg = $"保存配置失败: {CONFIG_FILE}\n{ex.Message}";
                DebugLog(msg);
                SafeBeginInvoke(() => MessageBox.Show(msg, "配置保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning));
            }
        }

        private void LoadConfig()
        {
            try
            {
                if (!File.Exists(CONFIG_FILE)) return;
                string data = File.ReadAllText(CONFIG_FILE);
                string[] parts = data.Split('|');
                if (parts.Length == 0) return;

                if (parts[0] == "V4")
                {
                    // V4.1: V4|音效|暂停触发|紧急触发名|修饰键| (tap|hold|模式|输出|频率)*8 (共45段)
                    // 旧V4: 无修饰键段(共44段), 修饰键保持默认"无"
                    soundEnabled = parts[1] == "1";
                    hotkeysEnabled = parts[2] == "1";
                    if (parts.Length > 3 && !string.IsNullOrWhiteSpace(parts[3]))
                        emergencyTriggerName = parts[3];

                    int idx;
                    if (parts.Length >= 45 && int.TryParse(parts[4], out int mIdx) && mIdx >= 0 && mIdx <= 7)
                    {
                        currentModifierIndex = mIdx;
                        currentModifier = mIdx switch
                        {
                            0 => ModifierKey.None,
                            1 => ModifierKey.Ctrl,
                            2 => ModifierKey.Alt,
                            3 => ModifierKey.Shift,
                            4 => ModifierKey.Ctrl | ModifierKey.Alt,
                            5 => ModifierKey.Ctrl | ModifierKey.Shift,
                            6 => ModifierKey.Alt | ModifierKey.Shift,
                            7 => ModifierKey.Ctrl | ModifierKey.Alt | ModifierKey.Shift,
                            _ => ModifierKey.None
                        };
                        idx = 5;
                    }
                    else
                    {
                        currentModifierIndex = 0;
                        currentModifier = ModifierKey.None;
                        idx = 4;
                    }

                    for (int i = 0; i < actions.Count && idx + 4 < parts.Length; i++)
                    {
                        actions[i].TapTriggerKey = parts[idx];
                        actions[i].HoldTriggerKey = parts[idx + 1];
                        actions[i].IsClickMode = parts[idx + 2] == "1";
                        if (!string.IsNullOrWhiteSpace(parts[idx + 3]))
                            actions[i].KeyValue = parts[idx + 3];
                        if (int.TryParse(parts[idx + 4], out int freq) && freq >= 1)
                            actions[i].Frequency = freq;
                        idx += 5;
                    }

                    var a0 = actions[0];
                    DebugLog($"LoadConfig V4.1: mod={currentModifierIndex} enabled={hotkeysEnabled} " +
                             $"slot1: tap='{a0.TapTriggerKey}' hold='{a0.HoldTriggerKey}' click={a0.IsClickMode} out='{a0.KeyValue}' freq={a0.Frequency}");
                }
                else if (int.TryParse(parts[0], out int modifierIndex))
                {
                    // 旧格式兼容:
                    // 最新旧格式: 4全局 + 5*4 actions = 24 parts (含紧急热键)
                    // 新旧格式:   3全局 + 5*3 actions = 18 parts
                    // 最旧格式:   2全局 + 5*3 actions = 17 parts
                    bool isLatestFormat = parts.Length >= 24;
                    bool isNewFormat = parts.Length >= 18 && !isLatestFormat;
                    bool isOldFormat = parts.Length >= 17 && !isNewFormat && !isLatestFormat;

                    if (isLatestFormat || isNewFormat || isOldFormat)
                    {
                        currentModifierIndex = modifierIndex;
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

                        string emergency = "";
                        if (isLatestFormat)
                        {
                            if (Enum.TryParse<Keys>(parts[3], out var ek))
                                emergency = ek.ToString();

                            int idx = 4;
                            for (int i = 0; i < actions.Count && idx + 3 < parts.Length; i++)
                            {
                                actions[i].TapTriggerKey = parts[idx]; // 旧热键 → 点按触发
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

                        if (!string.IsNullOrEmpty(emergency))
                            emergencyTriggerName = emergency;
                    }
                }
            }
            catch (Exception)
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
                cmbEmergencyHotkey.SelectedItem = emergencyTriggerName;

            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                var controls = action.Controls;
                if (controls == null) continue;

                if (controls.RbClick != null)
                    controls.RbClick.Checked = action.IsClickMode;
                if (controls.RbPress != null)
                    controls.RbPress.Checked = !action.IsClickMode;
                if (controls.CbKey != null)
                    controls.CbKey.SelectedItem = action.KeyValue;
                if (controls.NumFreq != null)
                    controls.NumFreq.Value = Math.Clamp(action.Frequency, (int)controls.NumFreq.Minimum, (int)controls.NumFreq.Maximum);
                if (controls.CmbTapTrigger != null)
                    controls.CmbTapTrigger.SelectedItem = string.IsNullOrEmpty(action.TapTriggerKey)
                        ? "无" : action.TapTriggerKey;
                if (controls.CmbHoldTrigger != null)
                    controls.CmbHoldTrigger.SelectedItem = string.IsNullOrEmpty(action.HoldTriggerKey)
                        ? "无" : action.HoldTriggerKey;
                if (controls.LblStatus != null)
                {
                    controls.LblStatus.Text = action.IsActive
                        ? (action.IsClickMode ? "●连点" : "●长按")
                        : "●空闲";
                    controls.LblStatus.ForeColor = action.IsActive ? Color.Red : Color.Green;
                }
                if (controls.BtnControl != null)
                {
                    controls.BtnControl.Text = action.IsActive ? "停止" : "启动";
                    controls.BtnControl.BackColor = action.IsActive ? Color.LightCoral : Color.LightGreen;
                }
            }

            UpdateRunSummary();
        }

        #endregion

        #region 按键列表

        private static string[] BuildKeyList(bool includeMouse, bool includeGamepad, bool includeNone)
        {
            var items = new List<string>();

            if (includeNone)
                items.Add("无");

            if (includeMouse)
            {
                items.Add("━━━ 鼠标 ━━━");
                items.Add("左键");
                items.Add("右键");
                items.Add("中键");
                items.Add("侧键1");
                items.Add("侧键2");

                if (includeGamepad)
                {
                    items.Add("━━━ 手柄 ━━━");
                    foreach (var (name, _) in GamepadButtonFlags)
                        items.Add(name);
                    items.AddRange(GamepadSpecialKeys);
                }
            }

            items.Add("━━━ 字母 ━━━");
            for (char c = 'A'; c <= 'Z'; c++)
                items.Add(c.ToString());

            items.Add("━━━ 数字 ━━━");
            for (int i = 0; i <= 9; i++)
                items.Add(i.ToString());

            items.Add("━━━ 符号 ━━━");
            items.Add("Space"); items.Add("Enter"); items.Add("Tab");
            items.Add("Backspace"); items.Add("Escape");
            items.Add("Minus"); items.Add("Equals");
            items.Add("LeftBracket"); items.Add("RightBracket");
            items.Add("Semicolon"); items.Add("Quote");
            items.Add("Comma"); items.Add("Period");
            items.Add("Slash"); items.Add("Backslash");
            items.Add("Tilde");

            items.Add("━━━ 功能键 ━━━");
            for (int i = 1; i <= 24; i++)
                items.Add($"F{i}");

            items.Add("━━━ 方向键 ━━━");
            items.Add("Left"); items.Add("Right");
            items.Add("Up"); items.Add("Down");

            items.Add("━━━ 编辑键 ━━━");
            items.Add("Home"); items.Add("End");
            items.Add("PageUp"); items.Add("PageDown");
            items.Add("Insert"); items.Add("Delete");

            items.Add("━━━ 修饰键 ━━━");
            items.Add("LCtrl"); items.Add("RCtrl");
            items.Add("LAlt"); items.Add("RAlt");
            items.Add("LShift"); items.Add("RShift");
            items.Add("LWin"); items.Add("RWin");
            items.Add("CapsLock");

            items.Add("━━━ 小键盘 ━━━");
            items.Add("NumLock"); items.Add("Divide");
            items.Add("Multiply"); items.Add("Subtract");
            items.Add("Add"); items.Add("Decimal");
            for (int i = 0; i <= 9; i++)
                items.Add($"NumPad{i}");

            return items.ToArray();
        }

        private static bool IsSeparatorItem(string item)
            => item != null && item.StartsWith("━━━");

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
                "Ctrl" => Keys.ControlKey,
                "Alt" => Keys.Menu,
                "Shift" => Keys.ShiftKey,
                "LCtrl" => Keys.LControlKey,
                "RCtrl" => Keys.RControlKey,
                "LAlt" => Keys.LMenu,
                "RAlt" => Keys.RMenu,
                "LShift" => Keys.LShiftKey,
                "RShift" => Keys.RShiftKey,
                "LWin" => Keys.LWin,
                "RWin" => Keys.RWin,
                "CapsLock" => Keys.CapsLock,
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
                _ when keyName.StartsWith("F") && int.TryParse(keyName.Substring(1), out int fn) && fn >= 1 && fn <= 24 =>
                    (Keys)(0x6F + fn),
                _ when keyName.Length == 1 && char.IsDigit(keyName[0]) =>
                    (Keys)Enum.Parse(typeof(Keys), "D" + keyName),
                _ when keyName.Length == 1 && char.IsLetter(keyName[0]) =>
                    (Keys)Enum.Parse(typeof(Keys), keyName),
                _ => Keys.None
            };
        }

        #endregion

        #region 界面构建

        private void InitializeComponent()
        {
            this.Size = new Size(900, 830);
            this.Text = "KeyForge - 8键连点/长按器";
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
                Size = new Size(850, 85),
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
                Text = "暂停触发(游戏模式)",
                Location = new Point(160, 22),
                Size = new Size(180, 26),
                Checked = false,
                Font = new Font("微软雅黑", 10),
                ForeColor = Color.DarkRed
            };
            chkPauseHotkeys.CheckedChanged += (s, e) =>
            {
                hotkeysEnabled = !chkPauseHotkeys.Checked;
                ResetTriggerEdges();
                _hookKeyState.Clear(); // 暂停期间不轮询, 清掉钩子按键镜像, 避免恢复后误触发
                SaveConfig();
            };

            lblTriggerHint = new Label
            {
                Text = "点按=开始/再按停止  按住=按住运行/松开停止",
                Location = new Point(350, 24),
                Size = new Size(470, 26),
                Font = new Font("微软雅黑", 9),
                ForeColor = Color.DarkBlue,
                TextAlign = ContentAlignment.MiddleLeft
            };

            Label lblModifier = new Label
            {
                Text = "修饰键:",
                Location = new Point(12, 52),
                Size = new Size(58, 26),
                Font = new Font("微软雅黑", 10)
            };
            cbModifier = new ComboBox
            {
                Location = new Point(70, 50),
                Size = new Size(95, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("微软雅黑", 10)
            };
            cbModifier.Items.AddRange(new object[] { "无", "Ctrl", "Alt", "Shift", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift", "Ctrl+Alt+Shift" });
            cbModifier.SelectedIndex = currentModifierIndex;
            cbModifier.SelectedIndexChanged += ModifierChanged;

            Label lblEmgHotkey = new Label
            {
                Text = "紧急停止:",
                Location = new Point(172, 52),
                Size = new Size(72, 26),
                Font = new Font("微软雅黑", 10)
            };

            cmbEmergencyHotkey = new ComboBox
            {
                Location = new Point(244, 50),
                Size = new Size(90, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                DropDownWidth = 180,
                Font = new Font("微软雅黑", 9)
            };
            foreach (var item in EmergencyKeyItems)
                cmbEmergencyHotkey.Items.Add(item);
            cmbEmergencyHotkey.SelectedItem = emergencyTriggerName;
            cmbEmergencyHotkey.SelectedIndexChanged += (s, e) =>
            {
                string? selected = cmbEmergencyHotkey.SelectedItem?.ToString();
                if (!string.IsNullOrEmpty(selected) && !IsSeparatorItem(selected))
                {
                    emergencyTriggerName = selected;
                    SaveConfig();
                }
            };

            btnSaveConfig = new Button
            {
                Text = "保存配置",
                Location = new Point(344, 48),
                Size = new Size(72, 30),
                BackColor = Color.LightBlue,
                Font = new Font("微软雅黑", 9, FontStyle.Bold)
            };
            btnSaveConfig.Click += (s, e) => SaveConfig();

            btnEmergencyStop = new Button
            {
                Text = "停止所有",
                Location = new Point(422, 48),
                Size = new Size(82, 30),
                BackColor = Color.LightCoral,
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };
            btnEmergencyStop.Click += BtnEmergencyStop_Click;

            lblRunSummary = new Label
            {
                Text = "运行中: 0/8",
                Location = new Point(514, 52),
                Size = new Size(150, 26),
                Font = new Font("微软雅黑", 10, FontStyle.Bold),
                ForeColor = Color.DarkGreen,
                TextAlign = ContentAlignment.MiddleLeft
            };

            gbGlobal.Controls.Add(chkSound);
            gbGlobal.Controls.Add(chkPauseHotkeys);
            gbGlobal.Controls.Add(lblTriggerHint);
            gbGlobal.Controls.Add(lblModifier);
            gbGlobal.Controls.Add(cbModifier);
            gbGlobal.Controls.Add(lblEmgHotkey);
            gbGlobal.Controls.Add(cmbEmergencyHotkey);
            gbGlobal.Controls.Add(btnSaveConfig);
            gbGlobal.Controls.Add(btnEmergencyStop);
            gbGlobal.Controls.Add(lblRunSummary);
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

            currentModifierIndex = Math.Max(0, cbModifier.SelectedIndex);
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

            SaveConfig();
        }

        private GroupBox CreateKeyPanel(KeyAction action)
        {
            var panel = new GroupBox
            {
                Text = action.Name,
                Size = new Size(850, 70),
                BackColor = Color.WhiteSmoke,
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };

            int y = 26;
            var controls = new KeyControlData();

            // 输出模式: 连点 / 长按
            controls.RbClick = new RadioButton
            {
                Text = "连点",
                Location = new Point(12, y),
                Size = new Size(55, 28),
                Checked = action.IsClickMode,
                Appearance = Appearance.Button,
                FlatStyle = FlatStyle.Flat,
                BackColor = action.IsClickMode ? Color.LightGreen : Color.WhiteSmoke,
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };
            controls.RbPress = new RadioButton
            {
                Text = "长按",
                Location = new Point(70, y),
                Size = new Size(55, 28),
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

            // 输出按键(含鼠标侧键)
            controls.CbKey = new ComboBox
            {
                Location = new Point(133, y - 2),
                Size = new Size(125, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                DropDownWidth = 180,
                Font = new Font("微软雅黑", 10)
            };
            foreach (var item in OutputKeyItems)
                controls.CbKey.Items.Add(item);
            controls.CbKey.SelectedItem = action.KeyValue;
            controls.CbKey.SelectedIndexChanged += (s, e) =>
            {
                string? selected = controls.CbKey.SelectedItem?.ToString();
                if (!string.IsNullOrEmpty(selected) && !IsSeparatorItem(selected))
                {
                    action.KeyValue = selected;
                    SaveConfig();
                }
                if (action.IsActive) StopAction(action);
            };
            panel.Controls.Add(controls.CbKey);

            // 频率
            controls.NumFreq = new NumericUpDown
            {
                Location = new Point(266, y - 2),
                Size = new Size(52, 28),
                Minimum = 1,
                Maximum = 500,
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
                Location = new Point(320, y),
                Size = new Size(40, 26),
                Font = new Font("微软雅黑", 10),
                TextAlign = ContentAlignment.MiddleLeft
            };
            panel.Controls.Add(controls.NumFreq);
            panel.Controls.Add(lblFreq);

            // 点按触发键: 按一下开始, 再按一下停止
            Label lblTap = new Label
            {
                Text = "点按",
                Location = new Point(364, y),
                Size = new Size(34, 26),
                Font = new Font("微软雅黑", 10),
                TextAlign = ContentAlignment.MiddleLeft
            };
            panel.Controls.Add(lblTap);

            controls.CmbTapTrigger = new ComboBox
            {
                Location = new Point(400, y - 2),
                Size = new Size(102, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                DropDownWidth = 180,
                Font = new Font("微软雅黑", 9)
            };
            foreach (var item in TriggerKeyItems)
                controls.CmbTapTrigger.Items.Add(item);
            controls.CmbTapTrigger.SelectedItem = string.IsNullOrEmpty(action.TapTriggerKey)
                ? "无" : action.TapTriggerKey;
            controls.CmbTapTrigger.SelectedIndexChanged += (s, e) =>
            {
                string? selected = controls.CmbTapTrigger.SelectedItem?.ToString();
                if (!string.IsNullOrEmpty(selected) && !IsSeparatorItem(selected))
                {
                    action.TapTriggerKey = selected == "无" ? "" : selected;
                    SaveConfig();
                }
            };
            panel.Controls.Add(controls.CmbTapTrigger);

            // 长按触发键: 按住运行, 松开停止
            Label lblHold = new Label
            {
                Text = "按住",
                Location = new Point(508, y),
                Size = new Size(34, 26),
                Font = new Font("微软雅黑", 10),
                TextAlign = ContentAlignment.MiddleLeft
            };
            panel.Controls.Add(lblHold);

            controls.CmbHoldTrigger = new ComboBox
            {
                Location = new Point(544, y - 2),
                Size = new Size(102, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                DropDownWidth = 180,
                Font = new Font("微软雅黑", 9)
            };
            foreach (var item in TriggerKeyItems)
                controls.CmbHoldTrigger.Items.Add(item);
            controls.CmbHoldTrigger.SelectedItem = string.IsNullOrEmpty(action.HoldTriggerKey)
                ? "无" : action.HoldTriggerKey;
            controls.CmbHoldTrigger.SelectedIndexChanged += (s, e) =>
            {
                string? selected = controls.CmbHoldTrigger.SelectedItem?.ToString();
                if (!string.IsNullOrEmpty(selected) && !IsSeparatorItem(selected))
                {
                    action.HoldTriggerKey = selected == "无" ? "" : selected;
                    SaveConfig();
                }
            };
            panel.Controls.Add(controls.CmbHoldTrigger);

            // 状态
            controls.LblStatus = new Label
            {
                Text = "●空闲",
                Location = new Point(652, y),
                Size = new Size(68, 26),
                ForeColor = Color.Green,
                Font = new Font("微软雅黑", 10, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft
            };
            panel.Controls.Add(controls.LblStatus);

            // 启动/停止按钮
            controls.BtnControl = new Button
            {
                Text = "启动",
                Location = new Point(722, y - 3),
                Size = new Size(70, 32),
                BackColor = Color.LightGreen,
                Font = new Font("微软雅黑", 10, FontStyle.Bold)
            };
            controls.BtnControl.Click += (s, e) => ToggleAction(action);
            panel.Controls.Add(controls.BtnControl);

            action.Controls = controls;

            return panel;
        }

        private void UpdateRunSummary()
        {
            if (lblRunSummary == null) return;
            int count = actions.Count(a => a.IsActive);
            lblRunSummary.Text = $"运行中: {count}/{actions.Count}";
        }

        #endregion

        #region 动作执行

        private static bool IsMouseKey(string key)
            => key == "左键" || key == "右键" || key == "中键" || key == "侧键1" || key == "侧键2";

        private void PressMouse(string keyName, bool isDown)
        {
            uint sent = SendMouseInput(keyName, isDown);
            if (sent == 0)
                DebugLog($"PressMouse({keyName},{isDown}) SendInput返回0! err={Marshal.GetLastWin32Error()}");

            // 记录注入时间: 供轮询在极短时间内忽略该键的按下状态, 避免自反馈
            MarkInjected(keyName);
        }

        private uint SendMouseInput(string keyName, bool isDown)
        {
            uint flag;
            uint data = 0;
            switch (keyName)
            {
                case "右键": flag = isDown ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP; break;
                case "中键": flag = isDown ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP; break;
                case "侧键1": flag = isDown ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP; data = 1; break;
                case "侧键2": flag = isDown ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP; data = 2; break;
                default: flag = isDown ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP; break;
            }

            var input = new INPUT
            {
                type = INPUT_MOUSE,
                u = new INPUTUNION
                {
                    mi = new MOUSEINPUT
                    {
                        dwFlags = flag,
                        mouseData = data,
                        dwExtraInfo = ZM_INJECT_TAG
                    }
                }
            };
            return SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
        }

        private static void MarkInjected(string keyName)
        {
            int idx = keyName switch
            {
                "左键" => 1,
                "右键" => 2,
                "中键" => 4,
                "侧键1" => 5,
                "侧键2" => 6,
                _ => -1
            };
            if (idx < 0) return;
            lock (_injectTickLock)
                _lastInjectTick[idx] = Environment.TickCount64;
        }

        // 该鼠标键是否在最近 SELF_INJECT_IGNORE_MS 内被我们自己注入过
        private static bool recentlyInjectedMouse(int vk)
        {
            if (vk < 0 || vk >= _lastInjectTick.Length) return false;
            long last;
            lock (_injectTickLock)
                last = _lastInjectTick[vk];
            if (last == 0) return false;
            return Environment.TickCount64 - last < SELF_INJECT_IGNORE_MS;
        }

        private void PerformKeyDown(Keys key) => SendKey((ushort)key, false);
        private void PerformKeyUp(Keys key) => SendKey((ushort)key, true);

        private void SendKey(ushort vk, bool isUp)
        {
            var input = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        dwFlags = isUp ? KEYEVENTF_KEYUP : KEYEVENTF_KEYDOWN,
                        dwExtraInfo = ZM_INJECT_TAG
                    }
                }
            };
            SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
        }

        /// <summary>
        /// 高精度延时: 以 stopwatch 为基准等到 ms 毫秒。
        /// 大段用 Sleep(计时精度已提升到1ms), 最后不到2ms的零头用自旋补齐, 保证节拍准确。
        /// </summary>
        private static void PreciseDelay(Stopwatch sw, int ms)
        {
            while (sw.ElapsedMilliseconds < ms)
            {
                long remain = ms - sw.ElapsedMilliseconds;
                if (remain > 15)
                    Thread.Sleep((int)(remain - 2));
                else if (remain > 2)
                    Thread.Sleep(1);
                else
                    Thread.SpinWait(100);
            }
        }

        private void StartAction(KeyAction action)
        {
            if (action.IsActive) return;

            action.CancelToken = new CancellationTokenSource();
            var token = action.CancelToken.Token;

            if (action.IsClickMode)
            {
                int frequency = action.Frequency;
                string keyValue = action.KeyValue;
                action.ClickThread = new Thread(() =>
                {
                    try
                    {
                        // 提升计时器精度到1ms, 让 Sleep(1) 真正睡1~2ms
                        timeBeginPeriod(1);

                        // 周期下限2ms: down/up 必须留出间隙, 间隔过小在目标程序里会被当成"按住"
                        int interval = Math.Max(2, 1000 / Math.Max(1, frequency));
                        // 按下~抬起之间的压住时长:
                        // 目标程序(尤其每帧轮询输入的游戏)需要足够长的按下脉冲才看得到这次点击;
                        // 若压得太短, 整个 down/up 脉冲会落在游戏两帧之间被整帧丢掉, 表现为"连点无效/时快时慢"。
                        // 60fps 游戏 30ms 脉冲可 100% 采样到(30fps 也约85%); 30ms 远小于常见的"按住"判定阈值,
                        // 不会被当成持续按住。频率高到间隔不足一半时按间隔收缩, 保证 down/up 仍有间隙。
                        int holdMs = Math.Min(30, Math.Max(1, interval / 2));
                        var stopwatch = new Stopwatch();
                        var callTimer = new Stopwatch();
                        DebugLog($"连点线程启动: out={keyValue} freq={frequency} interval={interval}ms holdMs={holdMs}ms");
                        int dbgCycles = 0;
                        long maxPulse = 0, maxCycle = 0, maxCall = 0, sumPulse = 0;

                        while (!token.IsCancellationRequested)
                        {
                            stopwatch.Restart();
                            try
                            {
                                if (IsMouseKey(keyValue))
                                {
                                    try
                                    {
                                        callTimer.Restart();
                                        PressMouse(keyValue, true);
                                        long downCall = callTimer.ElapsedMilliseconds;
                                        if (downCall > maxCall) maxCall = downCall;
                                        PreciseDelay(stopwatch, holdMs);
                                    }
                                    finally
                                    {
                                        // 保险: 保证每次 down 必有 up, 不在目标程序里残留按下状态
                                        callTimer.Restart();
                                        PressMouse(keyValue, false);
                                        long upCall = callTimer.ElapsedMilliseconds;
                                        if (upCall > maxCall) maxCall = upCall;
                                        if (stopwatch.ElapsedMilliseconds > maxPulse) maxPulse = stopwatch.ElapsedMilliseconds;
                                        sumPulse += stopwatch.ElapsedMilliseconds;
                                    }
                                }
                                else
                                {
                                    Keys key = GetKeyboardKeyFromName(keyValue);
                                    if (key != Keys.None)
                                    {
                                        try
                                        {
                                            PerformKeyDown(key);
                                            PreciseDelay(stopwatch, holdMs);
                                        }
                                        finally
                                        {
                                            PerformKeyUp(key);
                                        }
                                    }
                                }
                            }
                            catch (Exception)
                            {
                            }

                            // 精确等待到本周期结束(整个周期含 down/up 时间)
                            PreciseDelay(stopwatch, interval);
                            if (stopwatch.ElapsedMilliseconds > maxCycle) maxCycle = stopwatch.ElapsedMilliseconds;
                            dbgCycles++;
                            if (dbgCycles % 20 == 0)
                                DebugLog($"连点统计#{dbgCycles}: 周期目标{interval}ms 最大实际{maxCycle}ms | 脉冲目标{holdMs}ms 最大{maxPulse}ms 平均{sumPulse / Math.Max(1, Math.Min(dbgCycles, 20))}ms | 注入调用最大耗时{maxCall}ms");
                            if (dbgCycles % 20 == 0) { maxPulse = 0; maxCycle = 0; maxCall = 0; sumPulse = 0; }
                        }
                    }
                    finally
                    {
                        timeEndPeriod(1);
                    }
                }) { IsBackground = true };
                action.ClickThread.Start();
            }
            else
            {
                if (IsMouseKey(action.KeyValue))
                    PressMouse(action.KeyValue, true);
                else
                {
                    Keys key = GetKeyboardKeyFromName(action.KeyValue);
                    if (key != Keys.None)
                        PerformKeyDown(key);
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
                action.Controls.LblStatus.Text = action.IsClickMode ? "●连点" : "●长按";
                action.Controls.LblStatus.ForeColor = Color.Red;
            }
            UpdateRunSummary();
            PlaySound();
        }

        private void StopAction(KeyAction action)
        {
            if (!action.IsActive) return;

            action.HoldOwnedByTrigger = false;

            if (action.IsClickMode)
            {
                action.CancelToken?.Cancel();
                // 不再在 UI 线程上长等(原来 Join(500) 会卡界面最多半秒);
                // 线程是后台线程且会自行退出, 抬键由下面统一兜底
                action.ClickThread?.Join(80);
            }

            // 统一做一次"抬起"输出键: 连点模式作为保险(防异常残留按下状态), 长按模式正常弹起
            if (IsMouseKey(action.KeyValue))
                PressMouse(action.KeyValue, false);
            else
            {
                Keys key = GetKeyboardKeyFromName(action.KeyValue);
                if (key != Keys.None)
                    PerformKeyUp(key);
            }

            action.IsActive = false;
            action.CancelToken?.Dispose();
            action.CancelToken = null;

            if (action.Controls?.BtnControl != null)
            {
                action.Controls.BtnControl.Text = "启动";
                action.Controls.BtnControl.BackColor = Color.LightGreen;
            }
            if (action.Controls?.LblStatus != null)
            {
                action.Controls.LblStatus.Text = "●空闲";
                action.Controls.LblStatus.ForeColor = Color.Green;
            }
            UpdateRunSummary();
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
            PressMouse("左键", false);
            PressMouse("右键", false);
            PressMouse("中键", false);
            PressMouse("侧键1", false);
            PressMouse("侧键2", false);
            PlaySound();
        }

        private void BtnEmergencyStop_Click(object? sender, EventArgs e) => EmergencyReleaseAll();

        private void PlaySound()
        {
            if (soundEnabled)
            {
                MessageBeep(MB_ICONASTERISK);
            }
        }

        #endregion

        #region 触发轮询引擎

        private static bool IsVkDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        private bool AreModifiersDown()
        {
            if (currentModifier == ModifierKey.None) return true;
            if ((currentModifier & ModifierKey.Ctrl) != 0 && !IsVkDown(VK_CONTROL)) return false;
            if ((currentModifier & ModifierKey.Alt) != 0 && !IsVkDown(VK_MENU)) return false;
            if ((currentModifier & ModifierKey.Shift) != 0 && !IsVkDown(VK_SHIFT)) return false;
            return true;
        }

        private bool IsTriggerKeyDown(string keyName)
        {
            if (string.IsNullOrEmpty(keyName) || keyName == "无") return false;

            switch (keyName)
            {
                case "左键": return IsVkDown(VK_LBUTTON) && !recentlyInjectedMouse(VK_LBUTTON);
                case "右键": return IsVkDown(VK_RBUTTON) && !recentlyInjectedMouse(VK_RBUTTON);
                case "中键": return IsVkDown(VK_MBUTTON) && !recentlyInjectedMouse(VK_MBUTTON);
                case "侧键1": return IsVkDown(VK_XBUTTON1) && !recentlyInjectedMouse(VK_XBUTTON1);
                case "侧键2": return IsVkDown(VK_XBUTTON2) && !recentlyInjectedMouse(VK_XBUTTON2);
            }

            if (keyName.StartsWith("手柄"))
                return gamepadPressed.Contains(keyName);

            Keys vk = GetKeyboardKeyFromName(keyName);
            if (vk != Keys.None)
            {
                int v = (int)vk;
                // 被钩子监视的键, 其按下状态由钩子镜像提供(因为按下时会被吞掉, GetAsyncKeyState 读不到)
                if (_monitoredKeyboardVks.Contains(v) && _hookKeyState.TryGetValue(v, out bool down))
                    return down;
                return IsVkDown(v);
            }
            return false;
        }

        private int CallXInput(int userIndex, ref XINPUT_STATE state)
        {
            if (gamepadDllMode == GAMEPAD_MODE_DETECT || gamepadDllMode == GAMEPAD_MODE_XINPUT14)
            {
                try
                {
                    int result = XInputGetState14(userIndex, ref state);
                    gamepadDllMode = GAMEPAD_MODE_XINPUT14;
                    return result;
                }
                catch (DllNotFoundException) { gamepadDllMode = GAMEPAD_MODE_XINPUT9; }
                catch (EntryPointNotFoundException) { gamepadDllMode = GAMEPAD_MODE_XINPUT9; }
                catch (Exception) { gamepadDllMode = GAMEPAD_MODE_XINPUT9; }
            }

            if (gamepadDllMode == GAMEPAD_MODE_XINPUT9)
            {
                try
                {
                    return XInputGetState9(userIndex, ref state);
                }
                catch (DllNotFoundException) { gamepadDllMode = GAMEPAD_MODE_NONE; }
                catch (EntryPointNotFoundException) { gamepadDllMode = GAMEPAD_MODE_NONE; }
                catch (Exception) { gamepadDllMode = GAMEPAD_MODE_NONE; }
            }

            return -1;
        }

        #region 键盘低级钩子(拦截触发键, 防止穿透到游戏)

        private void RefreshMonitoredKeyboardVks()
        {
            var set = new HashSet<int>();
            foreach (var a in actions)
            {
                AddTriggerVk(set, a.TapTriggerKey);
                AddTriggerVk(set, a.HoldTriggerKey);
            }
            AddTriggerVk(set, emergencyTriggerName);
            _monitoredKeyboardVks = set;
        }

        private void AddTriggerVk(HashSet<int> set, string keyName)
        {
            if (string.IsNullOrEmpty(keyName) || keyName == "无") return;
            if (keyName.StartsWith("手柄") || IsMouseKey(keyName)) return; // 手柄/鼠标走轮询, 不拦截
            Keys vk = GetKeyboardKeyFromName(keyName);
            if (vk != Keys.None)
                set.Add((int)vk);
        }

        // 该 vk 是否对应"当前已激活的键盘触发键/紧急键": 是则吞掉, 不传给前台游戏
        private bool ShouldSuppressVk(int vk)
        {
            if (!hotkeysEnabled) return false;
            if (!_monitoredKeyboardVks.Contains(vk)) return false;

            Keys emg = GetKeyboardKeyFromName(emergencyTriggerName);
            if ((int)emg == vk && AreModifiersDown())
                return true;

            foreach (var a in actions)
            {
                if (!string.IsNullOrEmpty(a.TapTriggerKey) &&
                    (int)GetKeyboardKeyFromName(a.TapTriggerKey) == vk && AreModifiersDown())
                    return true;
                if (!string.IsNullOrEmpty(a.HoldTriggerKey) &&
                    (int)GetKeyboardKeyFromName(a.HoldTriggerKey) == vk && AreModifiersDown())
                    return true;
            }
            return false;
        }

        private IntPtr KeyboardHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 &&
                    (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN ||
                     wParam == (IntPtr)WM_KEYUP || wParam == (IntPtr)WM_SYSKEYUP))
                {
                    KBDLLHOOKSTRUCT info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    bool isUp = (info.flags & LLKHF_UP) != 0;
                    // 维护被监视键的按下状态镜像(供触发检测使用, 因为按下时会被吞掉)
                    if (_monitoredKeyboardVks.Contains(info.vkCode))
                        _hookKeyState[info.vkCode] = !isUp;
                    // 仅在"按下"时拦截已配置的键盘触发键; 抬起照常放行, 避免按键被永久吞掉
                    if (!isUp && ShouldSuppressVk(info.vkCode))
                        return (IntPtr)1;
                }
            }
            catch (Exception ex)
            {
                DebugLog("hook异常: " + ex.Message);
            }
            return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        private void InstallKeyboardHook()
        {
            if (_keyboardHook != IntPtr.Zero) return;
            try
            {
                _keyboardHookProc = KeyboardHookProc;
                using var curProcess = Process.GetCurrentProcess();
                using var curModule = curProcess.MainModule!;
                _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardHookProc,
                    GetModuleHandle(curModule.ModuleName), 0);
                if (_keyboardHook == IntPtr.Zero)
                    DebugLog("SetWindowsHookEx 失败: " + Marshal.GetLastWin32Error());
                else
                    DebugLog("键盘钩子已安装");
            }
            catch (Exception ex)
            {
                DebugLog("安装钩子异常: " + ex.Message);
            }
        }

        private void UninstallKeyboardHook()
        {
            if (_keyboardHook != IntPtr.Zero)
            {
                try { UnhookWindowsHookEx(_keyboardHook); } catch (Exception) { }
                _keyboardHook = IntPtr.Zero;
                _keyboardHookProc = null;
                DebugLog("键盘钩子已卸载");
            }
        }

        #endregion

        private void PollGamepad()
        {
            gamepadPressed.Clear();
            if (gamepadDllMode == GAMEPAD_MODE_NONE) return;

            try
            {
                for (int user = 0; user < 4; user++)
                {
                    XINPUT_STATE state = default;
                    int result = CallXInput(user, ref state);
                    if (result == 0)
                    {
                        ushort w = state.Gamepad.wButtons;
                        foreach (var (name, flag) in GamepadButtonFlags)
                        {
                            if ((w & flag) != 0)
                                gamepadPressed.Add(name);
                        }

                        if (state.Gamepad.bLeftTrigger >= XINPUT_TRIGGER_THRESHOLD)
                            gamepadPressed.Add("手柄LT");
                        if (state.Gamepad.bRightTrigger >= XINPUT_TRIGGER_THRESHOLD)
                            gamepadPressed.Add("手柄RT");

                        short lx = state.Gamepad.sThumbLX;
                        short ly = state.Gamepad.sThumbLY;
                        short rx = state.Gamepad.sThumbRX;
                        short ry = state.Gamepad.sThumbRY;

                        if (lx > XINPUT_THUMB_DEADZONE) gamepadPressed.Add("手柄左摇杆右");
                        else if (lx < -XINPUT_THUMB_DEADZONE) gamepadPressed.Add("手柄左摇杆左");
                        if (ly > XINPUT_THUMB_DEADZONE) gamepadPressed.Add("手柄左摇杆上");
                        else if (ly < -XINPUT_THUMB_DEADZONE) gamepadPressed.Add("手柄左摇杆下");

                        if (rx > XINPUT_THUMB_DEADZONE) gamepadPressed.Add("手柄右摇杆右");
                        else if (rx < -XINPUT_THUMB_DEADZONE) gamepadPressed.Add("手柄右摇杆左");
                        if (ry > XINPUT_THUMB_DEADZONE) gamepadPressed.Add("手柄右摇杆上");
                        else if (ry < -XINPUT_THUMB_DEADZONE) gamepadPressed.Add("手柄右摇杆下");

                        break; // 只取第一个已连接手柄
                    }
                }
            }
            catch (DllNotFoundException) { gamepadDllMode = GAMEPAD_MODE_NONE; }
            catch (EntryPointNotFoundException) { gamepadDllMode = GAMEPAD_MODE_NONE; }
        }

        private void SafeBeginInvoke(Action act)
        {
            try
            {
                if (IsHandleCreated && !IsDisposed && !Disposing)
                    BeginInvoke(act);
            }
            catch (Exception)
            {
            }
        }

        private void ProcessTriggersOnce(bool modsDown)
        {
            foreach (var action in actions)
            {
                // 1) 点按触发: 按一下开始/再按一下停止 (前沿触发, 松开后才会响应下一次)
                bool tapDown = !string.IsNullOrEmpty(action.TapTriggerKey)
                               && modsDown && IsTriggerKeyDown(action.TapTriggerKey);
                bool tapRising = tapDown && !action.TapDownLast;
                action.TapDownLast = tapDown;
                if (tapRising)
                {
                    SafeBeginInvoke(() => ToggleAction(action));
                }

                // 2) 长按触发: 按住=运行 / 松开=停止
                bool holdDown = !string.IsNullOrEmpty(action.HoldTriggerKey)
                                && modsDown && IsTriggerKeyDown(action.HoldTriggerKey);
                bool holdRising = holdDown && !action.HoldDownLast;
                bool holdFalling = !holdDown && action.HoldDownLast;
                action.HoldDownLast = holdDown;

                if (holdRising)
                {
                    SafeBeginInvoke(() =>
                    {
                        if (!action.IsActive)
                        {
                            action.HoldOwnedByTrigger = true;
                            StartAction(action);
                        }
                    });
                }
                if (holdFalling)
                {
                    SafeBeginInvoke(() =>
                    {
                        if (action.HoldOwnedByTrigger)
                        {
                            action.HoldOwnedByTrigger = false;
                            if (action.IsActive)
                                StopAction(action);
                        }
                    });
                }
            }

            // 紧急停止(点按)
            bool emgDown = modsDown && IsTriggerKeyDown(emergencyTriggerName);
            bool emgRising = emgDown && !emgDownLast;
            emgDownLast = emgDown;
            if (emgRising)
                SafeBeginInvoke(EmergencyReleaseAll);
        }

        private void ResetTriggerEdges()
        {
            emgDownLast = false;
            _hookKeyState.Clear(); // 清掉钩子按键镜像, 防止切换状态后误触发
            foreach (var action in actions)
            {
                action.TapDownLast = false;
                action.HoldDownLast = false;
            }
        }

        private void TriggerPollLoop()
        {
            DebugLog("TriggerPollLoop 进入");
            long cycles = 0;
            var prevState = new Dictionary<KeyAction, (bool t, bool h)>();
            while (pollKeepRunning)
            {
                try
                {
                    if (hotkeysEnabled)
                    {
                        PollGamepad();
                        bool modsDown = AreModifiersDown();
                        foreach (var a in actions)
                        {
                            bool h = !string.IsNullOrEmpty(a.HoldTriggerKey) && IsTriggerKeyDown(a.HoldTriggerKey);
                            bool t = !string.IsNullOrEmpty(a.TapTriggerKey) && IsTriggerKeyDown(a.TapTriggerKey);
                            prevState.TryGetValue(a, out var prev);
                            if (t != prev.t || h != prev.h)
                                DebugLog($"poll边沿: hold='{a.HoldTriggerKey}'({prev.h}->{h}) tap='{a.TapTriggerKey}'({prev.t}->{t}) mod={modsDown} active={a.IsActive}");
                            prevState[a] = (t, h);
                        }
                        ProcessTriggersOnce(modsDown);
                    }
                    else
                    {
                        ResetTriggerEdges();
                    }
                    cycles++;
                    Thread.Sleep(15);
                }
                catch (Exception ex)
                {
                    DebugLog("poll异常: " + ex.Message);
                    try { Thread.Sleep(200); } catch { }
                }
            }
            DebugLog("TriggerPollLoop 退出");
        }

        #endregion

        #region 生命周期

        private void Form1_Load(object? sender, EventArgs e)
        {
            DebugLog("Form1_Load 开始");
            DebugLog("配置路径: " + CONFIG_FILE);
            LoadConfig();
            ApplyConfigToUI();
            RefreshMonitoredKeyboardVks();
            InstallKeyboardHook();

            mousePosTimer?.Start();

            pollKeepRunning = true;
            pollThread = new Thread(TriggerPollLoop)
            {
                IsBackground = true,
                Name = "TriggerPollThread"
            };
            pollThread.Start();
            DebugLog("轮询线程已启动");
        }

        private void Form1_FormClosing(object? sender, FormClosingEventArgs e)
        {
            pollKeepRunning = false;
            EmergencyReleaseAll();
            StopPollThread();
            UninstallKeyboardHook();
            mousePosTimer?.Stop();
            SaveConfig();
        }

        private void StopPollThread()
        {
            try
            {
                pollThread?.Join(400);
            }
            catch (Exception)
            {
            }
            pollThread = null;
        }

        private void MousePosTimer_Tick(object? sender, EventArgs e)
        {
            if (lblMousePos != null)
            {
                Point pos = Cursor.Position;
                lblMousePos.Text = $"当前鼠标坐标: ({pos.X}, {pos.Y})";
            }
        }

        #endregion
    }
}
