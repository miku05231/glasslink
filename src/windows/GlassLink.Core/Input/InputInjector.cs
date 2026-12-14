using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using GlassLink.Core.Display;

namespace GlassLink.Core.Input;

public enum PointerAction
{
    Move,
    Down,
    Up,
    Wheel
}

public static class InputInjector
{
    private static MonitorRect _screen = new(0, 0, 1, 1);

    public static void SetTarget(MonitorRect target) => _target = target;

    private static MonitorRect _target = new(0, 0, 1920, 1080);

    public static MonitorRect Target => _target;

    public static (int X, int Y) LastAbsolute { get; private set; }

    public static void Pointer(PointerAction action, double nx, double ny, int button, int delta)
    {
        _screen = DisplayManager.GetVirtualDesktop();
        var x = _target.Left + (int)Math.Round(Math.Clamp(nx, 0, 1) * Math.Max(1, _target.Width - 1));
        var y = _target.Top + (int)Math.Round(Math.Clamp(ny, 0, 1) * Math.Max(1, _target.Height - 1));
        var absoluteX = (int)Math.Round((x - _screen.Left) * 65535.0 / Math.Max(1, _screen.Width - 1));
        var absoluteY = (int)Math.Round((y - _screen.Top) * 65535.0 / Math.Max(1, _screen.Height - 1));
        LastAbsolute = (absoluteX, absoluteY);

        switch (action)
        {
            case PointerAction.Move:
                SendMouse(MouseEventMove | MouseEventAbsolute | MouseEventVirtualDesk, absoluteX, absoluteY, 0);
                break;
            case PointerAction.Down:
                SendMouse(MouseEventMove | MouseEventAbsolute | MouseEventVirtualDesk, absoluteX, absoluteY, 0);
                SendMouse(ButtonDownFlag(button), absoluteX, absoluteY, 0);
                break;
            case PointerAction.Up:
                SendMouse(ButtonUpFlag(button), absoluteX, absoluteY, 0);
                break;
            case PointerAction.Wheel:
                SendMouse(MouseEventWheel, absoluteX, absoluteY, delta);
                break;
        }
    }

    public static void Key(int virtualKey, bool down)
    {
        var input = new Input
        {
            type = 1,
            data = new InputUnion
            {
                keyboard = new KeyboardInput
                {
                    wVk = (ushort)virtualKey,
                    dwFlags = down ? 0u : KeyboardEventKeyUp
                }
            }
        };
        SendInputs(new[] { input });
    }

    public static void Text(string text)
    {
        var inputs = new List<Input>(text.Length * 2);
        foreach (var ch in text)
        {
            inputs.Add(new Input
            {
                type = 1,
                data = new InputUnion
                {
                    keyboard = new KeyboardInput { wScan = ch, dwFlags = KeyboardEventUnicode }
                }
            });
            inputs.Add(new Input
            {
                type = 1,
                data = new InputUnion
                {
                    keyboard = new KeyboardInput { wScan = ch, dwFlags = KeyboardEventUnicode | KeyboardEventKeyUp }
                }
            });
        }

        if (inputs.Count > 0)
        {
            SendInputs(inputs.ToArray());
        }
    }

    private static uint ButtonDownFlag(int button) => button switch
    {
        1 => MouseEventRightDown,
        2 => MouseEventMiddleDown,
        _ => MouseEventLeftDown
    };

    private static uint ButtonUpFlag(int button) => button switch
    {
        1 => MouseEventRightUp,
        2 => MouseEventMiddleUp,
        _ => MouseEventLeftUp
    };

    private static void SendMouse(uint flags, int x, int y, int data)
    {
        var input = new Input
        {
            type = 0,
            data = new InputUnion
            {
                mouse = new MouseInput
                {
                    dx = x,
                    dy = y,
                    mouseData = data,
                    dwFlags = flags
                }
            }
        };
        SendInputs(new[] { input });
    }

    private static void SendInputs(Input[] inputs)
    {
        var size = Marshal.SizeOf<Input>();
        SendInput((uint)inputs.Length, inputs, size);
    }

    private const uint MouseEventMove = 0x0001;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const uint MouseEventRightDown = 0x0008;
    private const uint MouseEventRightUp = 0x0010;
    private const uint MouseEventMiddleDown = 0x0020;
    private const uint MouseEventMiddleUp = 0x0040;
    private const uint MouseEventWheel = 0x0800;
    private const uint MouseEventVirtualDesk = 0x4000;
    private const uint MouseEventAbsolute = 0x8000;
    private const uint KeyboardEventKeyUp = 0x0002;
    private const uint KeyboardEventUnicode = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint type;
        public InputUnion data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput mouse;

        [FieldOffset(0)]
        public KeyboardInput keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int dx;
        public int dy;
        public int mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);
}
