using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

/// <summary>How loud each side of a call is at one instant, as peaks from 0 to 1.</summary>
sealed class Levels
{
    public readonly float You, Claude;

    public Levels(float you, float claude)
    {
        You = you;
        Claude = claude;
    }
}

/// <summary>How loud the Claude app's call is now, read from the meters of Windows' volume mixer: no sound is recorded.</summary>
/// <remarks>The app counts as in a call while it listens to a microphone, dictation included.</remarks>
sealed class CallAudio
{
    const int Render = 0, Capture = 1, ActiveDevices = 1, ActiveSession = 1, AllContexts = 23;
    const uint QueryLimitedInformation = 0x1000;
    const string AppFile = @"\Antigravity.exe";

    readonly List<IAudioMeterInformation> microphone;
    readonly List<IAudioMeterInformation> voice;

    CallAudio(List<IAudioMeterInformation> microphone, List<IAudioMeterInformation> voice)
    {
        this.microphone = microphone;
        this.voice = voice;
    }

    /// <summary>Reports the levels about 30 times a second during a call, and null without one.</summary>
    /// <param name="report">Called on a thread of its own: looking for a call takes several milliseconds, which would make an animation stutter.</param>
    public static void Watch(Action<Levels> report)
    {
        new Thread(() => { while (true) ReportUntilNextSearch(report, Find()); }) { IsBackground = true, Name = "Call audio" }.Start();
    }

    /// <summary>Whether the app listens to a microphone now.</summary>
    public static bool IsListening()
    {
        return Find() != null;
    }

    static void ReportUntilNextSearch(Action<Levels> report, CallAudio call)
    {
        const int searchEveryMs = 400, frameMs = 33;
        if (call == null) { report(null); Thread.Sleep(searchEveryMs); return; }
        for (var waited = 0; waited < searchEveryMs; waited += frameMs)
        {
            report(new Levels(CalcPeak(call.microphone), CalcPeak(call.voice)));
            Thread.Sleep(frameMs);
        }
    }

    /// <returns>The call in progress; null when the app is not listening, or a sound device just went away.</returns>
    static CallAudio Find()
    {
        try
        {
            var microphone = FindAppMeters(Capture);
            return microphone.Count == 0 ? null : new CallAudio(microphone, FindAppMeters(Render));
        }
        catch (COMException) { return null; }
        catch (InvalidCastException) { return null; }
    }

    static float CalcPeak(List<IAudioMeterInformation> meters)
    {
        var highest = 0f;
        foreach (var meter in meters)
        {
            float peak;
            if (meter.GetPeakValue(out peak) == 0) highest = Math.Max(highest, peak);
        }
        return highest;
    }

    static List<IAudioMeterInformation> FindAppMeters(int flow)
    {
        var meters = new List<IAudioMeterInformation>();
        foreach (var session in ListSessions(flow))
        {
            int state;
            uint processId;
            if (session.GetState(out state) == 0 && state == ActiveSession && session.GetProcessId(out processId) == 0 && IsApp(processId)) meters.Add((IAudioMeterInformation)session);
            else Marshal.ReleaseComObject(session);
        }
        return meters;
    }

    static IEnumerable<IAudioSessionControl2> ListSessions(int flow)
    {
        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
        IMMDeviceCollection devices;
        int deviceCount;
        if (enumerator.EnumAudioEndpoints(flow, ActiveDevices, out devices) != 0 || devices.GetCount(out deviceCount) != 0) yield break;
        for (var i = 0; i < deviceCount; i++)
        {
            IMMDevice device;
            object manager;
            IAudioSessionEnumerator sessions;
            int sessionCount;
            var managerId = typeof(IAudioSessionManager2).GUID;
            if (devices.Item(i, out device) != 0 || device.Activate(ref managerId, AllContexts, IntPtr.Zero, out manager) != 0) continue;
            if (((IAudioSessionManager2)manager).GetSessionEnumerator(out sessions) != 0 || sessions.GetCount(out sessionCount) != 0) continue;
            for (var j = 0; j < sessionCount; j++)
            {
                object session;
                if (sessions.GetSession(j, out session) == 0) yield return (IAudioSessionControl2)session;
            }
        }
    }

    static bool IsApp(uint processId)
    {
        var process = OpenProcess(QueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero) return false;
        var path = new StringBuilder(1024);
        var length = path.Capacity;
        var isRead = QueryFullProcessImageName(process, 0, path, ref length);
        CloseHandle(process);
        return isRead && path.ToString().EndsWith(AppFile, StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);

    /* WARNING: COM calls these by position. Methods named _n are there to keep the place of the ones not used. */

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { [PreserveSig] int GetCount(out int count); [PreserveSig] int Item(int index, out IMMDevice device); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2 { void _1(); void _2(); [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions); }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator { [PreserveSig] int GetCount(out int count); [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session); }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11();
        [PreserveSig] int GetProcessId(out uint processId);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float peak); }
}
