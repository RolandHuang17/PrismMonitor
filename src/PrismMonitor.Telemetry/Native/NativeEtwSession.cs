using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace PrismMonitor.Telemetry.Native;

internal readonly ref struct NativeEtwEvent
{
    public readonly int ProcessId;
    public readonly Guid ProviderId;
    public readonly ushort EventId;
    public readonly byte Opcode;
    public readonly ReadOnlySpan<byte> Payload;

    public NativeEtwEvent(int processId, Guid providerId, ushort eventId, byte opcode, ReadOnlySpan<byte> payload)
    {
        ProcessId = processId;
        ProviderId = providerId;
        EventId = eventId;
        Opcode = opcode;
        Payload = payload;
    }
}

internal delegate void NativeEtwEventHandler(in NativeEtwEvent ev);

internal sealed unsafe class NativeEtwSession : IDisposable
{
    private const uint ErrorSuccess = 0;
    private const uint ErrorAccessDenied = 5;
    private const uint ErrorAlreadyExists = 183;

    private const uint EventTraceControlStop = 1;
    private const uint EventControlCodeEnableProvider = 1;
    private const byte TraceLevelInformation = 4;

    private const uint EventTraceRealTimeMode = 0x00000100;
    private const uint EventTraceSystemLoggerMode = 0x02000000;
    private const uint EventTraceFlagNetworkTcpIp = 0x00010000;
    private const uint ProcessTraceModeRealTime = 0x00000100;
    private const uint ProcessTraceModeEventRecord = 0x10000000;
    private const uint WnodeFlagTracedGuid = 0x00020000;
    private const ulong InvalidTraceHandle = ulong.MaxValue;

    private static readonly Guid SystemTraceControlGuid = new("9e814aad-3204-11d2-9a82-006008a86939");

    // Field-backed delegate keeps callback alive for ProcessTrace lifetime
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void EventRecordCallbackDelegate(nint eventRecordPtr);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint StartTraceW(out ulong traceHandle, string instanceName, nint properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ControlTraceW(ulong traceHandle, string? instanceName, nint properties, uint controlCode);

    [DllImport("advapi32.dll")]
    private static extern uint EnableTraceEx2(
        ulong traceHandle,
        ref Guid providerId,
        uint controlCode,
        byte level,
        ulong matchAnyKeyword,
        ulong matchAllKeyword,
        uint timeout,
        nint enableParameters);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern ulong OpenTraceW(nint logfile);

    [DllImport("advapi32.dll")]
    private static extern uint ProcessTrace(ulong[] handleArray, uint handleCount, nint startTime, nint endTime);

    [DllImport("advapi32.dll")]
    private static extern uint CloseTrace(ulong traceHandle);

    private readonly string _sessionName;
    private readonly NativeEtwEventHandler _handler;
    private readonly EventRecordCallbackDelegate _callback;
    private readonly nint _loggerNamePtr;

    private ulong _sessionHandle;
    private ulong _consumerHandle = InvalidTraceHandle;
    private Thread? _thread;
    private volatile bool _disposed;

    private NativeEtwSession(string sessionName, bool kernelNetworkSession, Guid[]? providers, NativeEtwEventHandler handler, string threadName)
    {
        _sessionName = sessionName;
        _handler = handler;
        _callback = OnEventRecord;
        _loggerNamePtr = Marshal.StringToHGlobalUni(sessionName);

        StartSession(kernelNetworkSession, providers, threadName);
    }

    public static NativeEtwSession StartProviderSession(
        string sessionName,
        Guid[] providers,
        NativeEtwEventHandler handler,
        string threadName)
        => new(sessionName, kernelNetworkSession: false, providers, handler, threadName);

    public static NativeEtwSession StartKernelNetworkSession(
        string sessionName,
        NativeEtwEventHandler handler,
        string threadName)
        => new(sessionName, kernelNetworkSession: true, providers: null, handler, threadName);

    private void StartSession(bool kernelNetworkSession, Guid[]? providers, string threadName)
    {
        StopExistingByName(_sessionName);

        uint err = TryStartTrace(kernelNetworkSession, out _sessionHandle);
        if (err == ErrorAlreadyExists)
        {
            StopExistingByName(_sessionName);
            err = TryStartTrace(kernelNetworkSession, out _sessionHandle);
        }

        if (err == ErrorAccessDenied)
        {
            Dispose();
            throw new UnauthorizedAccessException($"ETW session '{_sessionName}' requires elevated privileges.");
        }
        if (err != ErrorSuccess)
        {
            Dispose();
            throw new InvalidOperationException($"StartTraceW('{_sessionName}') failed with Win32 error {err}.");
        }

        if (!kernelNetworkSession && providers != null)
        {
            foreach (var guid in providers)
            {
                var p = guid;
                uint enErr = EnableTraceEx2(
                    _sessionHandle,
                    ref p,
                    EventControlCodeEnableProvider,
                    TraceLevelInformation,
                    ulong.MaxValue,
                    0,
                    0,
                    nint.Zero);
                if (enErr == ErrorAccessDenied)
                {
                    Dispose();
                    throw new UnauthorizedAccessException($"EnableTraceEx2({guid}) requires elevated privileges.");
                }
                if (enErr != ErrorSuccess)
                {
                    Dispose();
                    throw new InvalidOperationException($"EnableTraceEx2({guid}) failed with Win32 error {enErr}.");
                }
            }
        }

        // Exact x64 EVENT_TRACE_LOGFILEW size = 448 bytes
        nint logfilePtr = Marshal.AllocHGlobal(448);
        try
        {
            Unsafe.InitBlockUnaligned((void*)logfilePtr, 0, 448);
            // +8: LoggerName (LPWSTR)
            Marshal.WriteIntPtr(logfilePtr, 8, _loggerNamePtr);
            // +28: ProcessTraceMode
            Marshal.WriteInt32(logfilePtr, 28, unchecked((int)(ProcessTraceModeRealTime | ProcessTraceModeEventRecord)));
            // +424: EventRecordCallback
            nint cbPtr = Marshal.GetFunctionPointerForDelegate(_callback);
            Marshal.WriteIntPtr(logfilePtr, 424, cbPtr);

            _consumerHandle = OpenTraceW(logfilePtr);
        }
        finally
        {
            Marshal.FreeHGlobal(logfilePtr);
        }

        if (_consumerHandle == InvalidTraceHandle)
        {
            int lastErr = Marshal.GetLastWin32Error();
            Dispose();
            if (lastErr == ErrorAccessDenied)
                throw new UnauthorizedAccessException($"OpenTraceW('{_sessionName}') access denied.");
            throw new InvalidOperationException($"OpenTraceW('{_sessionName}') failed with Win32 error {lastErr}.");
        }

        _thread = new Thread(RunProcessTrace)
        {
            IsBackground = true,
            Name = threadName
        };
        _thread.Start();
    }

    private void RunProcessTrace()
    {
        try
        {
            ulong handle = _consumerHandle;
            if (handle == InvalidTraceHandle) return;
            ProcessTrace(new[] { handle }, 1, nint.Zero, nint.Zero);
        }
        catch
        {
            // Ignore shutdown interruption
        }
    }

    private uint TryStartTrace(bool kernelNetworkSession, out ulong traceHandle)
    {
        const int propsHeaderSize = 120;
        const int tailNameBytes = 512;
        const int totalSize = propsHeaderSize + tailNameBytes;

        nint propsPtr = Marshal.AllocHGlobal(totalSize);
        try
        {
            Unsafe.InitBlockUnaligned((void*)propsPtr, 0, totalSize);

            // WNODE_HEADER (+0..+47)
            Marshal.WriteInt32(propsPtr, 0, totalSize); // Wnode.BufferSize
            Guid sessionGuid = kernelNetworkSession ? SystemTraceControlGuid : Guid.NewGuid();
            Unsafe.WriteUnaligned((byte*)propsPtr + 24, sessionGuid);
            Marshal.WriteInt32(propsPtr, 40, 1); // Wnode.ClientContext = QPC
            Marshal.WriteInt32(propsPtr, 44, unchecked((int)WnodeFlagTracedGuid));

            // EVENT_TRACE_PROPERTIES (+48..+119)
            Marshal.WriteInt32(propsPtr, 48, 64); // BufferSize = 64 KB
            Marshal.WriteInt32(propsPtr, 52, 2);  // MinimumBuffers
            Marshal.WriteInt32(propsPtr, 56, 16); // MaximumBuffers
            uint logMode = EventTraceRealTimeMode | (kernelNetworkSession ? EventTraceSystemLoggerMode : 0u);
            Marshal.WriteInt32(propsPtr, 64, unchecked((int)logMode));
            Marshal.WriteInt32(propsPtr, 68, 1);  // FlushTimer = 1s
            Marshal.WriteInt32(propsPtr, 72, kernelNetworkSession ? unchecked((int)EventTraceFlagNetworkTcpIp) : 0);
            Marshal.WriteInt32(propsPtr, 112, 0); // LogFileNameOffset = 0
            Marshal.WriteInt32(propsPtr, 116, propsHeaderSize); // LoggerNameOffset = 120

            return StartTraceW(out traceHandle, _sessionName, propsPtr);
        }
        finally
        {
            Marshal.FreeHGlobal(propsPtr);
        }
    }

    private static void StopExistingByName(string sessionName)
    {
        const int totalSize = 120 + 512;
        nint propsPtr = Marshal.AllocHGlobal(totalSize);
        try
        {
            Unsafe.InitBlockUnaligned((void*)propsPtr, 0, totalSize);
            Marshal.WriteInt32(propsPtr, 0, totalSize);
            Marshal.WriteInt32(propsPtr, 116, 120);
            ControlTraceW(0, sessionName, propsPtr, EventTraceControlStop);
        }
        catch
        {
            // Ignore cleanup failure
        }
        finally
        {
            Marshal.FreeHGlobal(propsPtr);
        }
    }

    private void OnEventRecord(nint eventRecordPtr)
    {
        if (_disposed || eventRecordPtr == nint.Zero) return;

        try
        {
            byte* p = (byte*)eventRecordPtr;
            // Exact x64 EVENT_HEADER + EVENT_RECORD offsets
            int processId = Unsafe.ReadUnaligned<int>(p + 12);
            Guid providerId = Unsafe.ReadUnaligned<Guid>(p + 24);
            ushort eventId = Unsafe.ReadUnaligned<ushort>(p + 40);
            byte opcode = *(p + 45);
            ushort userDataLen = Unsafe.ReadUnaligned<ushort>(p + 86);
            nint userDataPtr = Unsafe.ReadUnaligned<nint>(p + 96);

            ReadOnlySpan<byte> payload = userDataPtr != nint.Zero && userDataLen > 0
                ? new ReadOnlySpan<byte>((void*)userDataPtr, userDataLen)
                : ReadOnlySpan<byte>.Empty;

            var ev = new NativeEtwEvent(processId, providerId, eventId, opcode, payload);
            _handler(in ev);
        }
        catch
        {
            // Never allow managed exception to escape unmanaged ETW callback
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        ulong consumer = _consumerHandle;
        _consumerHandle = InvalidTraceHandle;
        if (consumer != InvalidTraceHandle)
        {
            try { CloseTrace(consumer); } catch { }
        }

        if (_sessionHandle != 0)
        {
            const int totalSize = 120 + 512;
            nint propsPtr = Marshal.AllocHGlobal(totalSize);
            try
            {
                Unsafe.InitBlockUnaligned((void*)propsPtr, 0, totalSize);
                Marshal.WriteInt32(propsPtr, 0, totalSize);
                Marshal.WriteInt32(propsPtr, 116, 120);
                ControlTraceW(_sessionHandle, _sessionName, propsPtr, EventTraceControlStop);
            }
            catch { }
            finally
            {
                Marshal.FreeHGlobal(propsPtr);
            }
            _sessionHandle = 0;
        }
        else
        {
            StopExistingByName(_sessionName);
        }

        if (_loggerNamePtr != nint.Zero)
        {
            try { Marshal.FreeHGlobal(_loggerNamePtr); } catch { }
        }
    }
}
