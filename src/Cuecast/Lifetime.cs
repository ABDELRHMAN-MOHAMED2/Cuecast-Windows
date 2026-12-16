using Microsoft.Win32.SafeHandles;

// Prevent a capture process from continuing after the app crashes.
sealed class CaptureJob : SafeHandleZeroOrMinusOneIsInvalid
{
    [DllImport("kernel32.dll")]
    static extern nint CreateJobObject(nint attributes, string name);

    [DllImport("kernel32.dll")]
    static extern bool SetInformationJobObject(nint handle, int kind, nint data, uint size);

    [DllImport("kernel32.dll")]
    static extern bool AssignProcessToJobObject(nint job, nint proc);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(nint handle);

    protected override bool ReleaseHandle() => CloseHandle(handle);

    public CaptureJob(Process p)
        : base(true)
    {
        SetHandle(CreateJobObject(0, null));
        var block = Marshal.AllocHGlobal(144);
        try
        {
            Marshal.Copy(new byte[144], 0, block, 144);
            Marshal.WriteInt32(block, 16, 0x2000);
            if (
                IsInvalid
                || !SetInformationJobObject(handle, 9, block, 144)
                || !AssignProcessToJobObject(handle, p.Handle)
            )
            {
                if (!p.HasExited)
                    p.Kill();
                throw new Exception("Windows could not link the recorder lifetime to Cuecast.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(block);
        }
    }
}
