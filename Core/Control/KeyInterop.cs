using System;

namespace DS4Windows
{
    /// <summary>
    /// Keyboard keys with the same names and numbers as System.Windows.Input.Key: the names are shown in lists and logs.
    /// Order matters, a number of a key is an index of its Windows code in <see cref="KeyInterop"/>.
    /// </summary>
    public enum Key
    {
        None, Cancel, Back, Tab, LineFeed, Clear, Return, Enter = Return, Pause, Capital, CapsLock = Capital,
        KanaMode, HangulMode = KanaMode, JunjaMode, FinalMode, HanjaMode, KanjiMode = HanjaMode, Escape, ImeConvert, ImeNonConvert,
        ImeAccept, ImeModeChange, Space, Prior, PageUp = Prior, Next, PageDown = Next, End, Home, Left, Up, Right, Down, Select, Print,
        Execute, Snapshot, PrintScreen = Snapshot, Insert, Delete, Help, D0, D1, D2, D3, D4, D5, D6, D7, D8, D9, A, B, C, D, E, F, G, H, I,
        J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z, LWin, RWin, Apps, Sleep, NumPad0, NumPad1, NumPad2, NumPad3, NumPad4, NumPad5,
        NumPad6, NumPad7, NumPad8, NumPad9, Multiply, Add, Separator, Subtract, Decimal, Divide, F1, F2, F3, F4, F5, F6, F7, F8, F9, F10,
        F11, F12, F13, F14, F15, F16, F17, F18, F19, F20, F21, F22, F23, F24, NumLock, Scroll, LeftShift, RightShift, LeftCtrl, RightCtrl,
        LeftAlt, RightAlt, BrowserBack, BrowserForward, BrowserRefresh, BrowserStop, BrowserSearch, BrowserFavorites, BrowserHome,
        VolumeMute, VolumeDown, VolumeUp, MediaNextTrack, MediaPreviousTrack, MediaStop, MediaPlayPause, LaunchMail, SelectMedia,
        LaunchApplication1, LaunchApplication2, Oem1, OemSemicolon = Oem1, OemPlus, OemComma, OemMinus, OemPeriod, Oem2, OemQuestion = Oem2,
        Oem3, OemTilde = Oem3, AbntC1, AbntC2, Oem4, OemOpenBrackets = Oem4, Oem5, OemPipe = Oem5, Oem6, OemCloseBrackets = Oem6,
        Oem7, OemQuotes = Oem7, Oem8, Oem102, OemBackslash = Oem102, ImeProcessed, System, OemAttn, DbeAlphanumeric = OemAttn,
        OemFinish, DbeKatakana = OemFinish, OemCopy, DbeHiragana = OemCopy, OemAuto, DbeSbcsChar = OemAuto, OemEnlw, DbeDbcsChar = OemEnlw,
        OemBackTab, DbeRoman = OemBackTab, Attn, DbeNoRoman = Attn, CrSel, DbeEnterWordRegisterMode = CrSel,
        ExSel, DbeEnterImeConfigureMode = ExSel, EraseEof, DbeFlushString = EraseEof, Play, DbeCodeInput = Play,
        Zoom, DbeNoCodeInput = Zoom, NoName, DbeDetermineString = NoName, Pa1, DbeEnterDialogConversionMode = Pa1, OemClear,
        DeadCharProcessed,
    }

    /// <summary>Translates Windows virtual key codes to <see cref="Key"/> and back, as the WPF class with the same name did.</summary>
    public static class KeyInterop
    {
        // Zero is for keys that have no code of their own.
        private static readonly byte[] codes =
        {
            0, 3, 8, 9, 0, 12, 13, 19, 20, 21, 23, 24, 25, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46,
            47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85,
            86, 87, 88, 89, 90, 91, 92, 93, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114,
            115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129, 130, 131, 132, 133, 134, 135, 144, 145, 160, 161,
            162, 163, 164, 165, 166, 167, 168, 169, 170, 171, 172, 173, 174, 175, 176, 177, 178, 179, 180, 181, 182, 183, 186, 187, 188,
            189, 190, 191, 192, 193, 194, 219, 220, 221, 222, 223, 226, 229, 0, 240, 241, 242, 243, 244, 245, 246, 247, 248, 249, 250, 251,
            252, 253, 254, 0,
        };

        public static int VirtualKeyFromKey(Key key) => (uint)key < (uint)codes.Length ? codes[(int)key] : 0;

        public static Key KeyFromVirtualKey(int virtualKey) => virtualKey switch
        {
            <= 0 or > 255 => Key.None,
            0x10 => Key.LeftShift,
            0x11 => Key.LeftCtrl,
            0x12 => Key.LeftAlt,
            _ => (Key)Math.Max(Array.IndexOf(codes, (byte)virtualKey), 0),
        };
    }
}
