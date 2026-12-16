// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace FluentFlyout.Classes.Media;

internal sealed class WindowsSystemMediaKeySender : ISystemMediaKeySender
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private const uint InputKeyboard = 1;
    private const uint KeyEventKeyUp = 0x0002;

    public bool Send(SystemMediaKey key)
    {
        Input[] inputs =
        [
            CreateKeyboardInput(key, keyUp: false),
            CreateKeyboardInput(key, keyUp: true)
        ];

        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent == inputs.Length)
            return true;

        Logger.Error(
            "Failed to send system media key {0}: SendInput accepted {1} of {2} events, Win32 error {3}",
            key,
            sent,
            inputs.Length,
            Marshal.GetLastWin32Error());
        return false;
    }

    private static Input CreateKeyboardInput(SystemMediaKey key, bool keyUp)
    {
        return new Input
        {
            Type = InputKeyboard,
            Data = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = (ushort)key,
                    Flags = keyUp ? KeyEventKeyUp : 0
                }
            }
        };
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, Input[] inputs, int inputSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }
}
