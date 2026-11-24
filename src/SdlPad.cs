using System;
using System.Runtime.InteropServices;

namespace PadDesk
{
    internal sealed class SdlPad : IDisposable
    {
        const string Lib = "SDL3.dll";
        const CallingConvention C = CallingConvention.Cdecl;
        [StructLayout(LayoutKind.Explicit, Size = 128)]
        struct Event
        {
            [FieldOffset(0)] public uint Kind;
            [FieldOffset(16)] public uint Id;
            [FieldOffset(20)] public byte Index;
            [FieldOffset(24)] public short Axis;
        }
        [DllImport(Lib, CallingConvention=C)] static extern void SDL_SetMainReady();
        [DllImport(Lib, CallingConvention=C)] [return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_SetHint(string key, string value);
        [DllImport(Lib, CallingConvention=C)] [return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_Init(uint flags);
        [DllImport(Lib, CallingConvention=C)] static extern IntPtr SDL_GetError();
        [DllImport(Lib, CallingConvention=C)] static extern IntPtr SDL_GetGamepads(out int count);
        [DllImport(Lib, CallingConvention=C)] static extern void SDL_free(IntPtr ptr);
        [DllImport(Lib, CallingConvention=C)] static extern ushort SDL_GetGamepadVendorForID(uint id);
        [DllImport(Lib, CallingConvention=C)] static extern ushort SDL_GetGamepadProductForID(uint id);
        [DllImport(Lib, CallingConvention=C)] [return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_IsJoystickVirtual(uint id);
        [DllImport(Lib, CallingConvention=C)] static extern IntPtr SDL_OpenGamepad(uint id);
        [DllImport(Lib, CallingConvention=C)] static extern void SDL_CloseGamepad(IntPtr h);
        [DllImport(Lib, CallingConvention=C)] [return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_GamepadConnected(IntPtr h);
        [DllImport(Lib, CallingConvention=C)] static extern short SDL_GetGamepadAxis(IntPtr h,int axis);
        [DllImport(Lib, CallingConvention=C)] [return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_GetGamepadButton(IntPtr h,int button);
        [DllImport(Lib, CallingConvention=C)] [return: MarshalAs(UnmanagedType.I1)] static extern bool SDL_PollEvent(out Event e);
        [DllImport(Lib, CallingConvention=C)] static extern void SDL_Quit();

        readonly Action<Pad,long> sample;
        readonly Action<bool> connection;
        readonly bool acceptTestDevice;
        IntPtr handle;
        uint id;
        long nextScan;
        Pad pad;
        public bool Connected { get { return handle != IntPtr.Zero; } }
        public string Status { get; private set; }
        public SdlPad(Action<Pad,long> sample, Action<bool> connection, bool acceptTestDevice = false)
        {
            this.sample = sample;
            this.connection = connection;
            this.acceptTestDevice = acceptTestDevice;
            SDL_SetMainReady();
            SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS","1");
            SDL_SetHint("SDL_JOYSTICK_HIDAPI_SWITCH","1");
            if (!SDL_Init(0x2000)) throw new InvalidOperationException("无法启动手柄输入：" + Marshal.PtrToStringAnsi(SDL_GetError()));
        }

        void Drop()
        {
            if (!Connected) return;
            connection(false);
            SDL_CloseGamepad(handle);
            handle = IntPtr.Zero;
            id = 0;
            pad = new Pad();
            Status = null;
        }

        void Scan(long now)
        {
            nextScan = now + 1300;
            int count;
            IntPtr ids = SDL_GetGamepads(out count);
            try
            {
                for (int i=0; ids != IntPtr.Zero && i<count; i++)
                {
                    uint candidate = (uint)Marshal.ReadInt32(ids,i*4);
                    if (SDL_GetGamepadVendorForID(candidate)!=0x057e || SDL_GetGamepadProductForID(candidate)!=0x2009) continue;
                    if (SDL_IsJoystickVirtual(candidate) != acceptTestDevice) continue;
                    handle = SDL_OpenGamepad(candidate);
                    if (!Connected) { Status = "手柄暂时无法打开，正在重试"; continue; }
                    id = candidate;
                    pad = new Pad();
                    ReadState();
                    Status = null;
                    connection(true);
                    break;
                }
            }
            finally { SDL_free(ids); }
        }

        const Button Supported = Button.A | Button.B | Button.X | Button.Y | Button.L | Button.R |
                                 Button.Minus | Button.Plus | Button.Capture |
                                 Button.Left | Button.Right | Button.Up | Button.Down;
        void Digital(Button b, bool down)
        {
            if (down) pad.Keys |= b; else pad.Keys &= ~b;
        }
        void Axis(int index, short value)
        {
            double normalized = value < 0 ? value / 32768.0 : value / 32767.0;
            switch (index)
            {
                case 0: pad.X = normalized; break;
                case 1: pad.Y = normalized; break;
                case 3: pad.Scroll = normalized; break;
                case 4: case 5:
                    Button b = index == 4 ? Button.ZL : Button.ZR;
                    Digital(b, value >= (pad.Has(b) ? 7000 : 13000));
                    break;
            }
        }
        void ReadState()
        {
            for (int i=0; i<=15; i++)
            {
                Button b=(Button)(1<<i);
                if ((b & Supported)!=0) Digital(b,SDL_GetGamepadButton(handle,i));
            }
            for (int i=0; i<=5; i++) Axis(i,SDL_GetGamepadAxis(handle,i));
        }

        public void Tick(long now)
        {
            Event e;
            while (SDL_PollEvent(out e))
            {
                if (e.Kind == 0x653 && !Connected) nextScan = 0;
                if (!Connected || e.Id != id) continue;
                if (e.Kind == 0x654 || !SDL_GamepadConnected(handle)) { Drop(); continue; }
                if (e.Kind == 0x650) Axis(e.Index,e.Axis);
                else if ((e.Kind == 0x651 || e.Kind == 0x652) && e.Index < 16)
                    Digital((Button)(1<<e.Index) & Supported, e.Kind == 0x651);
                else continue;
                sample(pad,now);
            }
            if (Connected && !SDL_GamepadConnected(handle)) Drop();
            if (!Connected && now >= nextScan) Scan(now);
            if (Connected) { ReadState(); sample(pad,now); }
        }

        public void Dispose()
        {
            Drop();
            SDL_Quit();
        }
    }
}
