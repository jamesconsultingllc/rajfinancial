using System.Runtime.CompilerServices;

namespace RajFinancial.Api.Tests.Contracts;

/// <summary>Dates that a MemoryPack body can carry, because it copies a date as 8 raw bytes.</summary>
internal static class UnstorableDates
{
    /// <summary>One tick after the last date .NET can represent, marked as UTC.</summary>
    public static DateTime AfterMaxValue => Unsafe.BitCast<ulong, DateTime>((ulong)(DateTime.MaxValue.Ticks + 1) | (1UL << 62));
}
