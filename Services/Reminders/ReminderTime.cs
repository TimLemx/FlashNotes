using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using FlashNotes.Services.Localization;

namespace FlashNotes.Services.Reminders;

/// <summary>
/// Reading and writing reminder times in the reminder menu. The input understands German and
/// English, whatever language the UI is in (like the highlighter color names):
/// <list type="bullet">
/// <item><c>20</c>, <c>20m</c>, <c>1,5h</c>, <c>in 2 std</c>, <c>2d</c> – relative</item>
/// <item><c>14:30</c>, <c>14.30</c>, <c>14 uhr</c>, <c>2pm</c> – today, or tomorrow if already past</item>
/// <item><c>morgen 9</c>, <c>tomorrow 9:30</c>, <c>fr 10</c>, <c>übermorgen</c> – day plus optional time (default 9:00)</item>
/// <item><c>5.11. 14:00</c>, <c>05.11.2026 8:15</c>, <c>2026-11-05 14:00</c> – date plus optional time</item>
/// </list>
/// </summary>
public static partial class ReminderTime
{
    /// <summary>Time used when only a day is given ("morgen").</summary>
    private static readonly TimeSpan DefaultTime = TimeSpan.FromHours(9);

    [GeneratedRegex(@"^(?:in\s+)?(?<n>\d+(?:[.,]\d+)?)\s*(?<unit>m|min|mins|minute|minuten|minutes|h|std|stunde|stunden|hour|hours|d|tag|tage|tagen|day|days)?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RelativeRx();

    [GeneratedRegex(@"\b(?<y>\d{4})-(?<m>\d{1,2})-(?<d>\d{1,2})\b", RegexOptions.CultureInvariant)]
    private static partial Regex IsoDateRx();

    [GeneratedRegex(@"(?<!\d)(?<d>\d{1,2})\.(?<m>\d{1,2})\.(?<y>\d{4}|\d{2})?(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex DottedDateRx();

    [GeneratedRegex(@"(?<!\d)(?<h>\d{1,2})(?:[:.](?<min>\d{2}))?\s*(?<suffix>am|pm|uhr|h)?(?![\d\p{L}])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TimeRx();

    [GeneratedRegex(@"\b(um|at|am|on|next|nächsten|nächster|nächste|kommenden|kommender)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex FillerRx();

    /// <summary>Relative day words; checked longest first so "übermorgen" doesn't match "morgen".</summary>
    private static readonly (string Word, int Days)[] DayWords =
    [
        ("übermorgen", 2), ("day after tomorrow", 2), ("tomorrow", 1), ("morgen", 1), ("heute", 0), ("today", 0),
    ];

    private static readonly Dictionary<string, DayOfWeek> WeekDays = new(StringComparer.OrdinalIgnoreCase)
    {
        ["montag"] = DayOfWeek.Monday, ["mo"] = DayOfWeek.Monday, ["monday"] = DayOfWeek.Monday, ["mon"] = DayOfWeek.Monday,
        ["dienstag"] = DayOfWeek.Tuesday, ["di"] = DayOfWeek.Tuesday, ["tuesday"] = DayOfWeek.Tuesday, ["tue"] = DayOfWeek.Tuesday,
        ["mittwoch"] = DayOfWeek.Wednesday, ["mi"] = DayOfWeek.Wednesday, ["wednesday"] = DayOfWeek.Wednesday, ["wed"] = DayOfWeek.Wednesday,
        ["donnerstag"] = DayOfWeek.Thursday, ["do"] = DayOfWeek.Thursday, ["thursday"] = DayOfWeek.Thursday, ["thu"] = DayOfWeek.Thursday,
        ["freitag"] = DayOfWeek.Friday, ["fr"] = DayOfWeek.Friday, ["friday"] = DayOfWeek.Friday, ["fri"] = DayOfWeek.Friday,
        ["samstag"] = DayOfWeek.Saturday, ["sa"] = DayOfWeek.Saturday, ["saturday"] = DayOfWeek.Saturday, ["sat"] = DayOfWeek.Saturday,
        ["sonntag"] = DayOfWeek.Sunday, ["so"] = DayOfWeek.Sunday, ["sunday"] = DayOfWeek.Sunday, ["sun"] = DayOfWeek.Sunday,
    };

    [GeneratedRegex(@"\b(?<w>[\p{L}]+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex WordRx();

    /// <summary>
    /// Parses the free-text input of the reminder menu. Only times in the future count as
    /// valid. <paramref name="now"/> is local time.
    /// </summary>
    public static bool TryParse(string? input, DateTime now, out DateTime result)
    {
        result = default;
        var text = (input ?? string.Empty).Trim().ToLowerInvariant();
        if (text.Length == 0)
            return false;

        if (RelativeRx().Match(text) is { Success: true } rel)
        {
            if (!double.TryParse(rel.Groups["n"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n <= 0)
                return false;

            var unit = rel.Groups["unit"].Value;
            var span = unit switch
            {
                "" or "m" or "min" or "mins" or "minute" or "minuten" or "minutes" => TimeSpan.FromMinutes(n),
                "d" or "tag" or "tage" or "tagen" or "day" or "days" => TimeSpan.FromDays(n),
                _ => TimeSpan.FromHours(n),
            };

            if (span > TimeSpan.FromDays(3650))
                return false;

            result = now + span;
            return true;
        }

        DateTime? date = null;
        var explicitYear = false;
        var weekDay = false;

        if (IsoDateRx().Match(text) is { Success: true } iso)
        {
            if (!TryDate(iso.Groups["y"].Value, iso.Groups["m"].Value, iso.Groups["d"].Value, now, out var d))
                return false;
            date = d;
            explicitYear = true;
            text = Cut(text, iso);
        }
        else if (DottedDateRx().Match(text) is { Success: true } dotted)
        {
            explicitYear = dotted.Groups["y"].Success;
            if (!TryDate(dotted.Groups["y"].Value, dotted.Groups["m"].Value, dotted.Groups["d"].Value, now, out var d))
                return false;
            date = d;
            text = Cut(text, dotted);
        }

        foreach (var (word, days) in DayWords)
        {
            var index = text.IndexOf(word, StringComparison.Ordinal);
            if (index < 0)
                continue;
            if (date is not null)
                return false;

            date = now.Date.AddDays(days);
            text = text.Remove(index, word.Length);
            break;
        }

        if (date is null)
        {
            foreach (Match m in WordRx().Matches(text))
            {
                if (!WeekDays.TryGetValue(m.Groups["w"].Value, out var day))
                    continue;

                var ahead = ((int)day - (int)now.DayOfWeek + 7) % 7;
                date = now.Date.AddDays(ahead);
                weekDay = true;
                text = Cut(text, m);
                break;
            }
        }

        TimeSpan? time = null;
        if (TimeRx().Match(text) is { Success: true } t)
        {
            var hour = int.Parse(t.Groups["h"].Value, CultureInfo.InvariantCulture);
            var minute = t.Groups["min"].Success ? int.Parse(t.Groups["min"].Value, CultureInfo.InvariantCulture) : 0;
            var suffix = t.Groups["suffix"].Value;

            if (suffix is "am" or "pm")
            {
                if (hour is < 1 or > 12)
                    return false;
                hour = hour % 12 + (suffix == "pm" ? 12 : 0);
            }

            if (hour > 23 || minute > 59)
                return false;

            time = new TimeSpan(hour, minute, 0);
            text = Cut(text, t);
        }

        // Anything left that isn't a filler word ("um", "at", …) means we didn't understand the input.
        if (FillerRx().Replace(text, " ").Trim().Length > 0)
            return false;

        if (date is null && time is null)
            return false;

        var candidate = (date ?? now.Date) + (time ?? DefaultTime);

        if (candidate <= now)
        {
            if (date is null)
                candidate = candidate.AddDays(1);      // "14:30" after 14:30 → tomorrow
            else if (weekDay)
                candidate = candidate.AddDays(7);      // "fr 10" on Friday at noon → next Friday
            else if (!explicitYear && date.Value.Date < now.Date)
                candidate = candidate.AddYears(1);     // "5.1." in November → next January
        }

        if (candidate <= now)
            return false;

        result = candidate;
        return true;
    }

    /// <summary>
    /// Short, readable form for the header, the tabs and the notification: "today 14:30",
    /// "tomorrow 09:00", "Fri 10:00", "5 November 14:00".
    /// </summary>
    public static string Format(DateTimeOffset when, DateTime now)
    {
        var local = when.ToLocalTime().DateTime;
        var culture = Culture;
        var time = local.ToString("t", culture);
        var days = (local.Date - now.Date).Days;

        return days switch
        {
            0 => Loc.T("Reminder.Today", time),
            1 => Loc.T("Reminder.Tomorrow", time),
            > 1 and < 7 => $"{culture.DateTimeFormat.GetAbbreviatedDayName(local.DayOfWeek)} {time}",
            _ when local.Year == now.Year => $"{local.ToString("M", culture)} {time}",
            _ => $"{local.ToString("d", culture)} {time}",
        };
    }

    /// <summary>Just the time of day, e.g. "14:30" or "2:30 PM".</summary>
    public static string FormatTime(DateTimeOffset when) => when.ToLocalTime().DateTime.ToString("t", Culture);

    /// <summary>Compact form for the header pill (there is little room): "14:30", "Fri 10:00", "05.11.2026".</summary>
    public static string FormatShort(DateTimeOffset when, DateTime now)
    {
        var local = when.ToLocalTime().DateTime;
        var culture = Culture;
        var days = (local.Date - now.Date).Days;

        return days switch
        {
            0 => local.ToString("t", culture),
            > 0 and < 7 => $"{culture.DateTimeFormat.GetAbbreviatedDayName(local.DayOfWeek)} {local.ToString("t", culture)}",
            _ => local.ToString("d", culture),
        };
    }

    /// <summary>Date and time formats follow the app's language, not the Windows setting.</summary>
    private static CultureInfo Culture => Loc.Instance.Culture;

    private static bool TryDate(string year, string month, string day, DateTime now, out DateTime date)
    {
        date = default;
        var y = year.Length == 0 ? now.Year : int.Parse(year, CultureInfo.InvariantCulture);
        if (y < 100)
            y += 2000;

        var m = int.Parse(month, CultureInfo.InvariantCulture);
        var d = int.Parse(day, CultureInfo.InvariantCulture);
        if (m is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, m))
            return false;

        date = new DateTime(y, m, d);
        return true;
    }

    private static string Cut(string text, Match match) => text.Remove(match.Index, match.Length).Insert(match.Index, " ");
}
