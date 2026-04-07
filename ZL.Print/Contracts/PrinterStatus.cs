using System;

namespace ZL.Print.Contracts
{
    [Flags]
    public enum PrinterStatus
    {
        Unknown = 0,
        Ready = 1,
        Paused = 2,
        PaperOut = 4,
        HeadOpen = 8,
        RibbonOut = 16,
        Overheating = 32,
        BufferFull = 64,
        Offline = 128,
        Busy = 256,
        Standby = 512
    }
}
