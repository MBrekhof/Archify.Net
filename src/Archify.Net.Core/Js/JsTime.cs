using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Archify.Net;

// ponytail: V8 parity — Date.parse on the timeline schema's timestamp shape, Intl.DateTimeFormat time-zone acceptance and the
// formatToParts wall clock (render-timeline.mjs:61-133). Fixtures: tests/fixtures/js/dates.json, time-zones.json.
public static partial class Js
{
    // ponytail: V8 parity — msPerDay (ES Day(t)), used by ZoneWall's civil arithmetic.
    const long DayMs = 86_400_000;

    // ponytail: V8 parity — timeline.schema.json:128 with capture groups (JS `$` → `\z`).
    static readonly Regex IsoInstant = new(@"^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})(?::(\d{2})(?:\.(\d{1,3}))?)?(?:Z|([+-])(\d{2}):(\d{2}))\z", Es);
    // v3.5.0: a timeline may be written in calendar dates; ES reads those as UTC midnight.
    static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}\z", Es);
    public static bool IsDateOnly(string s) => IsoDate.IsMatch(s);
    // ponytail: V8 parity — the three fixed-offset zone spellings Intl accepts: +08:00, +0800, +08.
    static readonly Regex FixedOffset = new(@"^([+-])(\d{2})(?::?(\d{2}))?\z", Es);
    // ponytail: V8 parity — off-Windows fallback guard for TryFindSystemTimeZoneById, which also accepts Windows display ids
    // ("China Standard Time") that V8 rejects. On Windows the ICU list below excludes them by itself.
    static readonly Regex IanaShaped = new(@"/|^[A-Z]{3,4}\z", Es);

    // ponytail: V8 parity — Date.parse for the schema shape only; anything else is NaN (documented simplification: V8's legacy
    // parser accepts more, but the schema rejects those strings before any renderer runs, golden.mjs:192).
    public static double DateParse(string s)
    {
        var m = IsoInstant.Match(IsDateOnly(s) ? s + "T00:00Z" : s);
        if (!m.Success) return double.NaN;
        int G(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].ValueSpan) : 0;
        int mo = G(2), d = G(3), h = G(4), mi = G(5), sec = G(6);
        int frac = m.Groups[7].Success ? int.Parse(m.Groups[7].Value.PadRight(3, '0')) : 0;   // .5 = 500 ms, .12 = 120 ms
        int oh = G(9), om = G(10);
        if (mo is < 1 or > 12 || d is < 1 or > 31 || mi > 59 || sec > 59 || oh > 23 || om > 59) return double.NaN;
        if (h > 24 || (h == 24 && (mi | sec | frac) != 0)) return double.NaN;   // 24 only as 24:00[:00[.000]]
        long offsetMs = (oh * 60L + om) * 60_000 * (m.Groups[8].Value == "-" ? -1 : 1);
        return DaysFromCivil(G(1), mo, d) * DayMs + h * 3_600_000L + mi * 60_000L + sec * 1000L + frac - offsetMs;   // day 30 of Feb overflows into March, like MakeDay
    }

    /// <summary>
    /// True iff <c>new Intl.DateTimeFormat('en-US', { timeZone: id })</c> does not throw (time-zones.json "valid"). IANA ids match
    /// case-insensitively against ICU's own list, as V8 does.
    /// Deviation, by host: a Windows host with icu.dll gets the full ICU list. On non-Windows hosts the list is not read, and only
    /// exact-case IANA ids are accepted, through TimeZoneInfo. On Windows without icu.dll (builds before 10 1903, Server 2019)
    /// TimeZoneInfo cannot resolve IANA ids, so only UTC and fixed-offset zones are accepted.
    /// Deviation: ids V8's ICU knows and the Windows ICU does not are rejected; the set varies with the OS build. With ICU 72.1 it is
    /// Asia/Urumqi, Asia/Kashgar, Antarctica/Vostok and America/Coyhaique.
    /// </summary>
    // ponytail: V8 parity — rule order: UTC, fixed offset, exact IANA→Windows mapping, then the ICU case-insensitive list.
    public static bool IsIanaTimeZone(string id) =>
        id == "UTC" || FixedOffsetMs(id) is not null || TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out _)
        || (IcuZones.Value is null
            ? IanaShaped.IsMatch(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _)
            : CanonicalZoneId(id) is not null);

    // ponytail: V8 parity — ICU's spelling of a zone id, matched case-insensitively ("asia/shanghai" → "Asia/Shanghai"); null when
    // ICU does not list it or the ICU list is unavailable (non-Windows, or Windows without icu.dll).
    internal static string? CanonicalZoneId(string id) => IcuZones.Value?.GetValueOrDefault(id);

    // ponytail: V8 parity — ICU's zone ids (aliases included, no two differ only by case), read once; null when unavailable.
    static readonly Lazy<Dictionary<string, string>?> IcuZones = new(() =>
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            int status = 0;
            var e = Icu.ucal_openTimeZones(ref status);
            if (status > 0 || e == IntPtr.Zero) return null;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                for (IntPtr p; (p = Icu.uenum_unext(e, out int len, ref status)) != IntPtr.Zero;)
                    if (Marshal.PtrToStringUni(p, len) is { } zone) map[zone] = zone;
            }
            finally { Icu.uenum_close(e); }
            map.Remove("Factory");   // the one id of ICU's list that V8 rejects
            Icu.At("UTC", 0, Icu.Offset); Icu.At("UTC", 0, Icu.Next);   // a missing ucal_* export degrades here, not in ZoneWall
            return status > 0 ? null : map;
        }
        catch { return null; }   // ponytail: any failure (no icu.dll before Windows 10 1903, missing export, …) degrades to the exact-case path
    });

    // ponytail: the OS icu.dll (Windows 10 1903+), Windows-only. Linux keeps TimeZoneInfo by choice: its tzdata is newer than its ICU's,
    // whose exports also carry version suffixes (ucal_open_74).
    static class Icu
    {
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr ucal_openTimeZones(ref int status);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr uenum_unext(IntPtr e, out int len, ref int status);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern void uenum_close(IntPtr e);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern IntPtr ucal_open(string zoneId, int length, IntPtr locale, int type, ref int status);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern void ucal_setMillis(IntPtr calendar, double ms, ref int status);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int ucal_get(IntPtr calendar, int field, ref int status);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern sbyte ucal_getTimeZoneTransitionDate(IntPtr calendar, int type, out double ms, ref int status);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern void ucal_close(IntPtr calendar);

        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern IntPtr ubrk_open(int type, string locale, IntPtr text, int length, ref int status);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int ubrk_next(IntPtr iterator);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern void ubrk_close(IntPtr iterator);

        static bool wordBreaksFailed = !OperatingSystem.IsWindows();

        // Intl.Segmenter word granularity with ICU's dictionaries (WB-001); null when the OS has no usable icu.dll. Opened per call: an
        // iterator is not thread-safe, and it points into the text, which stays pinned until it is closed.
        internal static List<string>? WordBreaks(string text)
        {
            if (wordBreaksFailed) return null;
            var pin = GCHandle.Alloc(text, GCHandleType.Pinned);
            var iterator = IntPtr.Zero;
            try
            {
                var status = 0;
                iterator = ubrk_open(1 /* UBRK_WORD */, "", pin.AddrOfPinnedObject(), text.Length, ref status);
                if (status > 0 || iterator == IntPtr.Zero) { wordBreaksFailed = true; return null; }
                var words = new List<string>();
                var start = 0;
                for (var end = ubrk_next(iterator); end >= 0; end = ubrk_next(iterator)) { words.Add(text[start..end]); start = end; }
                return words;
            }
            catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { wordBreaksFailed = true; return null; }
            finally
            {
                if (iterator != IntPtr.Zero) ubrk_close(iterator);
                pin.Free();
            }
        }

        internal delegate double Query(IntPtr calendar, ref int status);

        // One question to a calendar of `zone` (an id from IcuZones: ucal_open answers an unknown id with Etc/Unknown and no error)
        // set to `ms`. Opened per call, a few microseconds: a UCalendar is not thread-safe.
        internal static double At(string zone, double ms, Query query)
        {
            var status = 0;
            var calendar = ucal_open(zone, zone.Length, IntPtr.Zero, 1 /* UCAL_GREGORIAN */, ref status);
            try
            {
                ucal_setMillis(calendar, ms, ref status);
                var result = query(calendar, ref status);
                return status > 0 ? throw new InvalidOperationException($"ICU error {status} for time zone {zone}") : result;
            }
            finally { ucal_close(calendar); }
        }

        // UCAL_ZONE_OFFSET + UCAL_DST_OFFSET
        internal static double Offset(IntPtr calendar, ref int status) => ucal_get(calendar, 15, ref status) + ucal_get(calendar, 16, ref status);
        // The zone's next (0) or previous (2) offset change; -∞ when there is none.
        internal static double Next(IntPtr calendar, ref int status) => ucal_getTimeZoneTransitionDate(calendar, 0, out var ms, ref status) != 0 ? ms : double.NegativeInfinity;
        internal static double Previous(IntPtr calendar, ref int status) => ucal_getTimeZoneTransitionDate(calendar, 2, out var ms, ref status) != 0 ? ms : double.NegativeInfinity;
    }

    // ponytail: V8 parity — ±HH[:MM] / ±HHMM with hour ≤ 23 and minute ≤ 59; `+08` means +08:00. Null when not a fixed offset.
    static long? FixedOffsetMs(string id)
    {
        var m = FixedOffset.Match(id);
        if (!m.Success) return null;
        int h = int.Parse(m.Groups[2].ValueSpan), mi = m.Groups[3].Success ? int.Parse(m.Groups[3].ValueSpan) : 0;
        if (h > 23 || mi > 59) return null;
        return (h * 60L + mi) * 60_000 * (m.Groups[1].Value == "-" ? -1 : 1);
    }

    // ponytail: V8 parity — one formatToParts row: two-digit fields, BC years as 1 - year (so year 0 → "0").
    public readonly record struct WallClock(string Y, string Mo, string D, string H, string Mi, string S);

    // ponytail: V8 parity — wall(ms), render-timeline.mjs:116-119. Callers gate the zone with IsIanaTimeZone (TimeZoneInfo throws otherwise).
    // Deviation (stated): named zones use the OS's zone data, not V8's; see NamedOffsetMs.
    public static WallClock ZoneWall(string timeZone, double ms)
    {
        long floorMs = (long)Math.Floor(ms / 1000) * 1000;
        long offsetMs = FixedOffsetMs(timeZone) ?? NamedOffsetMs(CanonicalZoneId(timeZone) ?? timeZone, floorMs);
        long local = floorMs + offsetMs, days = FloorDiv(local, DayMs), t = local - days * DayMs;
        var (y, mo, d) = CivilFromDays(days);
        static string Two(long v) => Num(v).PadLeft(2, '0');
        return new(Num(y), Two(mo), Two(d), Two(t / 3_600_000), Two(t / 60_000 % 60), Two(t / 1000 % 60));
    }

    // TZ-001 (Martin, 2026-12-19: hybrid). TimeZoneInfo has the current rules (Windows Update; icu.dll's tzdata stays at 2022g), but no
    // history before its own first rule, and not every id. ICU answers for those ids and for instants before HistoryStart.
    static long NamedOffsetMs(string zone, long ms) =>
        IcuZones.Value is { } icu && icu.ContainsKey(zone) && ms < HistoryStart.GetOrAdd(zone, FindHistoryStart)
            ? (long)Icu.At(zone, ms, Icu.Offset)
            : ZoneOffsetMs(TimeZoneInfo.FindSystemTimeZoneById(zone), ms);

    const double IcuDataEnd = 1672531200000;   // 2023-01-01T00:00:00Z

    static readonly ConcurrentDictionary<string, double> HistoryStart = new(StringComparer.Ordinal);

    // The instant from which TimeZoneInfo is asked: +∞ for an id it cannot resolve; the zone's last change for a zone it has one
    // offset and no rules for; otherwise its first dated rule, or the end of local mean time when its first rule has no start.
    // Never after 2023-01-01 for an id it knows: icu.dll's 2022g has nothing to add from there.
    static double FindHistoryStart(string zone)
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var z)) return double.PositiveInfinity;
        if (z.GetAdjustmentRules() is not [var first, ..]) return Math.Min(IcuDataEnd, Icu.At(zone, MaxMs, Icu.Previous));
        var rule = (first.DateStart.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond;
        return Math.Min(IcuDataEnd, Math.Max(rule, Icu.At(zone, MinMs - 366 * DayMs, Icu.Next)));
    }

    // ponytail: V8 parity — ZoneWall's offset lookup (fixture: time-zones.json `wall`; JsTimeTests past-MaxValue fact).
    // The instant is clamped into the DateTime range for the lookup only: past MaxValue the last rule continues as V8's does
    // (Sydney at year 10000 is +11:00, not BaseUtcOffset); below MinValue there is no rule, so the base offset results.
    // Integer ticks: TimeSpan.TotalMilliseconds is a double and rounds MaxMs up past DateTime.MaxValue (9999-12-31T24:00Z threw).
    static readonly long MinMs = (DateTime.MinValue.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond,
        MaxMs = (DateTime.MaxValue.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond;
    static long ZoneOffsetMs(TimeZoneInfo z, long ms) =>
        (long)z.GetUtcOffset(DateTime.UnixEpoch.AddMilliseconds(Math.Clamp(ms, MinMs, MaxMs))).TotalMilliseconds;

    // ponytail: V8 parity — ES floor(t / msPerDay) for negative instants (year 0000 and BC rows of time-zones.json).
    static long FloorDiv(long a, long b) => a / b - (a % b < 0 ? 1 : 0);

    // ponytail: V8 parity — Howard Hinnant's days_from_civil (proleptic Gregorian, day 0 = 1970-01-01), the arithmetic of V8's MakeDay.
    internal static long DaysFromCivil(long y, int m, int d)
    {
        if (m <= 2) y--;
        long era = (y >= 0 ? y : y - 399) / 400, yoe = y - era * 400;
        long doy = (153 * (m > 2 ? m - 3 : m + 9) + 2) / 5 + d - 1, doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
        return era * 146097 + doe - 719468;
    }

    // ponytail: V8 parity — Hinnant's civil_from_days, inverse of DaysFromCivil.
    internal static (long y, int m, int d) CivilFromDays(long z)
    {
        z += 719468;
        long era = (z >= 0 ? z : z - 146096) / 146097, doe = z - era * 146097;
        long yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365, doy = doe - (365 * yoe + yoe / 4 - yoe / 100), mp = (5 * doy + 2) / 153;
        int d = (int)(doy - (153 * mp + 2) / 5 + 1), m = (int)(mp < 10 ? mp + 3 : mp - 9);
        return (yoe + era * 400 + (m <= 2 ? 1 : 0), m, d);
    }
}
