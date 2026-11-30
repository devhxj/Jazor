import { IsFiniteCore, IsNaNCore } from "./DoubleModule.js";
import { CreateLocalDate, CreateLocalDateTime, CreateUtcDate, FormatDateOnlyText, GetDaysInMonth, GetInt64HashCode, JDateOnly, JDateTime, JDateTimeOffset, JTimeOnly, JTimeSpan, Pad2, Pad7, PadLeft, RequireGregorianCalendar } from "./RuntimeModule.js";
import { _5ad63706a889c294 } from "./StringModule.js";
function get_ZeroTicks() {
  return 0n;
}
function get_UnixEpochTicks() {
  return BigInt("621355968000000000");
}
function get_FileTimeUnixEpochTicks() {
  return BigInt("116444736000000000");
}
function get_TicksPerMicrosecond() {
  return BigInt("10");
}
function get_TicksPerMillisecond() {
  return BigInt("10000");
}
function get_TicksPerSecond() {
  return BigInt("10000000");
}
function get_TicksPerMinute() {
  return BigInt("600000000");
}
function get_TicksPerHour() {
  return BigInt("36000000000");
}
function get_TicksPerDay() {
  return BigInt("864000000000");
}
function get_OffsetMinuteTicks() {
  return BigInt("600000000");
}
function get_MaxOffsetTicks() {
  return BigInt("504000000000");
}
function get_MaxDateTimeTicks() {
  return BigInt("3155378975999999999");
}
function get_MinUnixTimeMilliseconds() {
  return BigInt("-62135596800000");
}
function get_MaxUnixTimeMilliseconds() {
  return BigInt("253402300799999");
}
function get_MinUnixTimeSeconds() {
  return BigInt("-62135596800");
}
function get_MaxUnixTimeSeconds() {
  return BigInt("253402300799");
}
function get_DateTimeKindUtc() {
  return 1;
}
function get_DateTimeKindLocal() {
  return 2;
}
function get_MinValueMilliseconds() {
  return -62135596800000;
}
function get_DateTimeStylesNoCurrentDateDefault() {
  return 8;
}
function get_DateTimeStylesAdjustToUniversal() {
  return 16;
}
function get_DateTimeStylesAssumeLocal() {
  return 32;
}
function get_DateTimeStylesAssumeUniversal() {
  return 64;
}
function get_AllowedDateTimeStylesMask() {
  return 255;
}
function EnsureWholeNumber(value, message) {
  if (isNaN(value) || Math.floor(value) !== value || value < Number.MIN_SAFE_INTEGER || value > Number.MAX_SAFE_INTEGER)
    throw new Error(message);
}
function CreateDateTimeOffset_f2ff91c46d03d8b1(utcDateTime, offsetTicks) {
  return CreateDateTimeOffset_f442cad46b92b9e6(utcDateTime, offsetTicks, get_ZeroTicks());
}
function CreateDateTimeOffset_f442cad46b92b9e6(utcDateTime, offsetTicks, utcSubMillisecondTicks) {
  let utcTicks = BigInt(utcDateTime.getTime()) * get_TicksPerMillisecond() + utcSubMillisecondTicks + get_UnixEpochTicks();
  ValidateDateTimeOffsetRange(utcTicks, offsetTicks);
  return new JDateTimeOffset("$ctor_edd22711399c52b9", utcDateTime, offsetTicks, utcSubMillisecondTicks);
}
function CreateDefaultDateTimeOffset() {
  return CreateDateTimeOffset_f2ff91c46d03d8b1(new Date(get_MinValueMilliseconds()), get_ZeroTicks());
}
function ValidateDateTimeOffsetRange(utcTicks, offsetTicks) {
  ValidateOffsetTicks(offsetTicks);
  if (utcTicks < get_ZeroTicks() || utcTicks > get_MaxDateTimeTicks())
    throw new Error("ArgumentOutOfRangeException: The UTC time and offset must produce a DateTimeOffset within range.");
  let ticks = utcTicks + offsetTicks;
  if (ticks < get_ZeroTicks() || ticks > get_MaxDateTimeTicks())
    throw new Error("ArgumentOutOfRangeException: The UTC time and offset must produce a DateTimeOffset within range.");
}
function ValidateOffsetTicks(offsetTicks) {
  if (offsetTicks % get_OffsetMinuteTicks() !== 0n)
    throw new Error("ArgumentException: Offset must be specified in whole minutes.");
  if (offsetTicks < -get_MaxOffsetTicks() || offsetTicks > get_MaxOffsetTicks())
    throw new Error("ArgumentOutOfRangeException: Offset must be within plus or minus 14 hours.");
}
function ValidateMicrosecond(microsecond) {
  if (Math.floor(microsecond) !== microsecond || microsecond < 0 || microsecond > 999)
    throw new Error("ArgumentOutOfRangeException: Microsecond must be between 0 and 999.");
}
function CreateLocalTicks(year, month, day, hour, minute, second, millisecond) {
  let utc = CreateUtcDate(year, month, day);
  utc.setUTCHours(hour, minute, second, millisecond);
  if (utc.getUTCFullYear() !== year || utc.getUTCMonth() + 1 !== month || utc.getUTCDate() !== day || utc.getUTCHours() !== hour || utc.getUTCMinutes() !== minute || utc.getUTCSeconds() !== second || utc.getUTCMilliseconds() !== millisecond)
    throw new Error("ArgumentOutOfRangeException: The supplied date or time component is out of range.");
  return BigInt(utc.getTime()) * get_TicksPerMillisecond() + get_UnixEpochTicks();
}
function GetDateTimeInstantTicks(dateTime) {
  if (dateTime.kind === get_DateTimeKindUtc()) {
    let date = dateTime.date;
    return BigInt(Date.UTC(date.getFullYear(), date.getMonth(), date.getDate(), date.getHours(), date.getMinutes(), date.getSeconds(), date.getMilliseconds())) * get_TicksPerMillisecond() + dateTime.subMillisecondTicks + get_UnixEpochTicks();
  }
  return BigInt(dateTime.date.getTime()) * get_TicksPerMillisecond() + dateTime.subMillisecondTicks + get_UnixEpochTicks();
}
function GetDateTimeTicks(dateTime) {
  let date = dateTime.date;
  return BigInt(Date.UTC(date.getFullYear(), date.getMonth(), date.getDate(), date.getHours(), date.getMinutes(), date.getSeconds(), date.getMilliseconds())) * get_TicksPerMillisecond() + dateTime.subMillisecondTicks + get_UnixEpochTicks();
}
function GetUtcTicks(instance) {
  return BigInt(instance.utcDateTime.getTime()) * get_TicksPerMillisecond() + instance.utcSubMillisecondTicks + get_UnixEpochTicks();
}
function GetTicks(instance) {
  return GetUtcTicks(instance) + instance.offsetTicks;
}
function CreateFromUtcTicks(utcTicks, offsetTicks) {
  ValidateDateTimeOffsetRange(utcTicks, offsetTicks);
  let ticksSinceUnixEpoch = utcTicks - get_UnixEpochTicks();
  let milliseconds = ticksSinceUnixEpoch / get_TicksPerMillisecond();
  let utcSubMillisecondTicks = ticksSinceUnixEpoch % get_TicksPerMillisecond();
  if (utcSubMillisecondTicks < get_ZeroTicks()) {
    milliseconds -= BigInt(1);
    utcSubMillisecondTicks += get_TicksPerMillisecond();
  }
  return CreateDateTimeOffset_f442cad46b92b9e6(new Date(Number(milliseconds)), offsetTicks, utcSubMillisecondTicks);
}
function NormalizeSubMillisecondTicks(ticks) {
  let remainder = (ticks - get_UnixEpochTicks()) % get_TicksPerMillisecond();
  return remainder < get_ZeroTicks() ? remainder + get_TicksPerMillisecond() : remainder;
}
function ValidateOffset(offset) {
  ValidateOffsetTicks(offset.ticks);
}
function AddMonthsCore(instance, months) {
  EnsureWholeNumber(months, "ArgumentOutOfRangeException: Months value must be a whole number.");
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  let year = local.getUTCFullYear();
  let monthIndex = (year - 1) * 12 + local.getUTCMonth() + months;
  let newYear = Math.floor(monthIndex / 12) + 1;
  let newMonthIndex = (($dividend, $divisor) => ($nonzero => {
    {
      if ($nonzero === 0)
        throw new Error("DivideByZeroException");
      if ($dividend === -2147483648 && $nonzero === -1)
        throw new Error("OverflowException");
    }
    return $dividend % $divisor + 0;
  })($divisor))(monthIndex, 12);
  if (newMonthIndex < 0)
    newMonthIndex = newMonthIndex + 12 | 0;
  let newMonth = newMonthIndex + 1 | 0;
  let day = local.getUTCDate();
  let daysInMonth = GetDaysInMonth(newYear, newMonth);
  let newDay = day > daysInMonth ? daysInMonth : day;
  let localTicks = CreateLocalTicks(newYear, newMonth, newDay, local.getUTCHours(), local.getUTCMinutes(), local.getUTCSeconds(), local.getUTCMilliseconds()) + instance.utcSubMillisecondTicks;
  return CreateFromUtcTicks(localTicks - instance.offsetTicks, instance.offsetTicks);
}
function CreateWithLocalOffset_ba94003d284edb26(utcDateTime) {
  let offsetTicks = BigInt(-utcDateTime.getTimezoneOffset() | 0) * get_OffsetMinuteTicks();
  return CreateDateTimeOffset_f2ff91c46d03d8b1(utcDateTime, offsetTicks);
}
function CreateWithLocalOffset_7936bc6a8d621f87(utcTicks) {
  let utcDateTime = CreateFromUtcTicks(utcTicks, get_ZeroTicks()).utcDateTime;
  let offsetTicks = BigInt(-utcDateTime.getTimezoneOffset() | 0) * get_OffsetMinuteTicks();
  return CreateFromUtcTicks(utcTicks, offsetTicks);
}
function GetOffsetLocalDate(instance) {
  return new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
}
function GetProviderLocale(provider) {
  let locale, numberFormat;
  if (typeof provider === "string" && (locale = provider, true))
    return locale;
  if (provider instanceof Intl.NumberFormat && (numberFormat = provider, true))
    return numberFormat.resolvedOptions().locale;
  return (new Intl.DateTimeFormat).resolvedOptions().locale;
}
function JoinFormatParts(parts) {
  let text = "";
  for (let i = 0; i < parts.length; i = i + 1 | 0)
    text += parts[i].value;
  return text;
}
function GetInvariantMonthName(month) {
  switch (month | 0) {
    case 1:
      return "January";
    case 2:
      return "February";
    case 3:
      return "March";
    case 4:
      return "April";
    case 5:
      return "May";
    case 6:
      return "June";
    case 7:
      return "July";
    case 8:
      return "August";
    case 9:
      return "September";
    case 10:
      return "October";
    case 11:
      return "November";
    case 12:
      return "December";
    default:
      throw new Error("ArgumentOutOfRangeException: Month must be between 1 and 12.");
  }
}
function GetInvariantAbbreviatedMonthName(month) {
  switch (month | 0) {
    case 1:
      return "Jan";
    case 2:
      return "Feb";
    case 3:
      return "Mar";
    case 4:
      return "Apr";
    case 5:
      return "May";
    case 6:
      return "Jun";
    case 7:
      return "Jul";
    case 8:
      return "Aug";
    case 9:
      return "Sep";
    case 10:
      return "Oct";
    case 11:
      return "Nov";
    case 12:
      return "Dec";
    default:
      throw new Error("ArgumentOutOfRangeException: Month must be between 1 and 12.");
  }
}
function GetInvariantDayName(dayOfWeek) {
  switch (dayOfWeek | 0) {
    case 0:
      return "Sunday";
    case 1:
      return "Monday";
    case 2:
      return "Tuesday";
    case 3:
      return "Wednesday";
    case 4:
      return "Thursday";
    case 5:
      return "Friday";
    case 6:
      return "Saturday";
    default:
      throw new Error("ArgumentOutOfRangeException: DayOfWeek must be between 0 and 6.");
  }
}
function GetInvariantAbbreviatedDayName(dayOfWeek) {
  switch (dayOfWeek | 0) {
    case 0:
      return "Sun";
    case 1:
      return "Mon";
    case 2:
      return "Tue";
    case 3:
      return "Wed";
    case 4:
      return "Thu";
    case 5:
      return "Fri";
    case 6:
      return "Sat";
    default:
      throw new Error("ArgumentOutOfRangeException: DayOfWeek must be between 0 and 6.");
  }
}
function IsAsciiLetter(value) {
  return value.charCodeAt(0) >= "A".charCodeAt(0) && value.charCodeAt(0) <= "Z".charCodeAt(0) || value.charCodeAt(0) >= "a".charCodeAt(0) && value.charCodeAt(0) <= "z".charCodeAt(0);
}
function GetLocalizedMonthName(locale, month, abbreviated) {
  if (locale.length === 0)
    return abbreviated ? GetInvariantAbbreviatedMonthName(month) : GetInvariantMonthName(month);
  return JoinFormatParts(new Intl.DateTimeFormat(locale, { month: abbreviated ? "short" : "long", timeZone: "UTC" }).formatToParts(new Date(Date.UTC(2000, month - 1, 1))));
}
function GetLocalizedDayName(locale, dayOfWeek, abbreviated) {
  if (locale.length === 0)
    return abbreviated ? GetInvariantAbbreviatedDayName(dayOfWeek) : GetInvariantDayName(dayOfWeek);
  return JoinFormatParts(new Intl.DateTimeFormat(locale, { weekday: abbreviated ? "short" : "long", timeZone: "UTC" }).formatToParts(new Date(Date.UTC(2024, 0, 7 + dayOfWeek))));
}
function GetDateSeparator(locale) {
  if (locale.length === 0)
    return "/";
  let parts = new Intl.DateTimeFormat(locale, {
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    timeZone: "UTC"
  }).formatToParts(new Date(Date.UTC(2000, 0, 2)));
  for (let i = 0; i < parts.length; i = i + 1 | 0) {
    let part = parts[i];
    if (part.type === "literal" && part.value.length !== 0)
      return part.value;
  }
  return "/";
}
function GetTimeSeparator(locale) {
  if (locale.length === 0)
    return ":";
  let parts = new Intl.DateTimeFormat(locale, {
    hour: "2-digit",
    minute: "2-digit",
    hour12: false,
    timeZone: "UTC"
  }).formatToParts(new Date(Date.UTC(2000, 0, 2, 3, 4, 5)));
  for (let i = 0; i < parts.length; i = i + 1 | 0) {
    let part = parts[i];
    if (part.type === "literal" && part.value.length !== 0)
      return part.value;
  }
  return ":";
}
function GetLocalizedDayPeriod(date, locale) {
  if (locale.length === 0)
    return date.getUTCHours() < 12 ? "AM" : "PM";
  let parts = new Intl.DateTimeFormat(locale, {
    hour: "numeric",
    hour12: true,
    timeZone: "UTC"
  }).formatToParts(date);
  for (let i = 0; i < parts.length; i = i + 1 | 0) {
    let part = parts[i];
    if (part.type === "dayPeriod")
      return part.value;
  }
  return date.getUTCHours() < 12 ? "AM" : "PM";
}
function FormatOffsetTicks(offsetTicks, count) {
  let negative = offsetTicks < 0n;
  let absolute = negative ? -offsetTicks : offsetTicks;
  let totalMinutes = absolute / get_OffsetMinuteTicks();
  let hours = Number(totalMinutes / BigInt(60));
  let minutes = Number(totalMinutes % BigInt(60));
  let sign = negative ? "-" : "+";
  if (count <= 1)
    return sign + hours;
  if (count === 2)
    return sign + Pad2(hours);
  return sign + Pad2(hours) + ":" + Pad2(minutes);
}
function FormatInvariantGeneralDateTimeOffset(instance, includeSeconds, includeOffset) {
  let local = GetOffsetLocalDate(instance);
  let text = Pad2(local.getUTCMonth() + 1) + "/" + Pad2(local.getUTCDate()) + "/" + PadLeft(local.getUTCFullYear().toString(), 4) + " " + Pad2(local.getUTCHours()) + ":" + Pad2(local.getUTCMinutes());
  if (includeSeconds)
    text += ":" + Pad2(local.getUTCSeconds());
  if (includeOffset)
    text += " " + FormatOffsetTicks(instance.offsetTicks, 3);
  return text;
}
function FormatInvariantShortDate(instance) {
  let local = GetOffsetLocalDate(instance);
  return Pad2(local.getUTCMonth() + 1) + "/" + Pad2(local.getUTCDate()) + "/" + PadLeft(local.getUTCFullYear().toString(), 4);
}
function FormatInvariantLongDate(instance) {
  let local = GetOffsetLocalDate(instance);
  return GetInvariantDayName(local.getUTCDay()) + ", " + Pad2(local.getUTCDate()) + " " + GetInvariantMonthName(local.getUTCMonth() + 1) + " " + PadLeft(local.getUTCFullYear().toString(), 4);
}
function FormatInvariantTime(instance, includeSeconds) {
  let local = GetOffsetLocalDate(instance);
  let text = Pad2(local.getUTCHours()) + ":" + Pad2(local.getUTCMinutes());
  if (includeSeconds)
    text += ":" + Pad2(local.getUTCSeconds());
  return text;
}
function FormatMonthDay(instance, provider) {
  let locale = GetProviderLocale(provider);
  if (locale.length === 0) {
    let local = GetOffsetLocalDate(instance);
    return GetInvariantMonthName(local.getUTCMonth() + 1) + " " + Pad2(local.getUTCDate());
  }
  return FormatOffsetLocaleDateTime(GetOffsetLocalDate(instance), locale, { month: "long", day: "2-digit" });
}
function FormatYearMonth(instance, provider) {
  let locale = GetProviderLocale(provider);
  if (locale.length === 0) {
    let local = GetOffsetLocalDate(instance);
    return PadLeft(local.getUTCFullYear().toString(), 4) + " " + GetInvariantMonthName(local.getUTCMonth() + 1);
  }
  return FormatOffsetLocaleDateTime(GetOffsetLocalDate(instance), locale, { year: "numeric", month: "long" });
}
function FormatFullDateTime(instance, includeSeconds, provider) {
  return FormatLongDate(instance, provider) + " " + FormatTime(instance, includeSeconds, provider);
}
function FormatRfc1123DateTimeOffset(instance) {
  let utc = instance.utcDateTime;
  return GetInvariantAbbreviatedDayName(utc.getUTCDay()) + ", " + Pad2(utc.getUTCDate()) + " " + GetInvariantAbbreviatedMonthName(utc.getUTCMonth() + 1) + " " + PadLeft(utc.getUTCFullYear().toString(), 4) + " " + Pad2(utc.getUTCHours()) + ":" + Pad2(utc.getUTCMinutes()) + ":" + Pad2(utc.getUTCSeconds()) + " GMT";
}
function FormatLocaleDateTime(date, locale, options) {
  return JoinFormatParts(new Intl.DateTimeFormat(locale, options).formatToParts(date));
}
function FormatOffsetLocaleDateTime(date, locale, options) {
  return JoinFormatParts(new Intl.DateTimeFormat(locale, {
    localeMatcher: options.localeMatcher,
    weekday: options.weekday,
    era: options.era,
    year: options.year,
    month: options.month,
    day: options.day,
    hour: options.hour,
    minute: options.minute,
    second: options.second,
    timeZoneName: options.timeZoneName,
    formatMatcher: options.formatMatcher,
    hour12: options.hour12,
    timeZone: "UTC"
  }).formatToParts(date));
}
function FormatGeneralDateTimeOffset(instance, includeSeconds, includeOffset, provider) {
  let locale = GetProviderLocale(provider);
  if (locale.length === 0)
    return FormatInvariantGeneralDateTimeOffset(instance, includeSeconds, includeOffset);
  let text = FormatOffsetLocaleDateTime(GetOffsetLocalDate(instance), locale, {
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    second: includeSeconds ? "2-digit" : null,
    hour12: false
  });
  if (includeOffset)
    text += " " + FormatOffsetTicks(instance.offsetTicks, 3);
  return text;
}
function FormatShortDate(instance, provider) {
  let locale = GetProviderLocale(provider);
  if (locale.length === 0)
    return FormatInvariantShortDate(instance);
  return FormatOffsetLocaleDateTime(GetOffsetLocalDate(instance), locale, {
    year: "numeric",
    month: "2-digit",
    day: "2-digit"
  });
}
function FormatLongDate(instance, provider) {
  let locale = GetProviderLocale(provider);
  if (locale.length === 0)
    return FormatInvariantLongDate(instance);
  return FormatOffsetLocaleDateTime(GetOffsetLocalDate(instance), locale, {
    weekday: "long",
    year: "numeric",
    month: "long",
    day: "2-digit"
  });
}
function FormatTime(instance, includeSeconds, provider) {
  let locale = GetProviderLocale(provider);
  if (locale.length === 0)
    return FormatInvariantTime(instance, includeSeconds);
  return FormatOffsetLocaleDateTime(GetOffsetLocalDate(instance), locale, {
    hour: "2-digit",
    minute: "2-digit",
    second: includeSeconds ? "2-digit" : null,
    hour12: false
  });
}
function FormatUniversalSortableDateTimeOffset(instance) {
  let utc = instance.utcDateTime;
  return FormatDateOnlyText(utc.getUTCFullYear(), utc.getUTCMonth() + 1, utc.getUTCDate()) + " " + Pad2(utc.getUTCHours()) + ":" + Pad2(utc.getUTCMinutes()) + ":" + Pad2(utc.getUTCSeconds()) + "Z";
}
function FormatSortableDateTimeOffset(instance) {
  let local = GetOffsetLocalDate(instance);
  return FormatDateOnlyText(local.getUTCFullYear(), local.getUTCMonth() + 1, local.getUTCDate()) + "T" + Pad2(local.getUTCHours()) + ":" + Pad2(local.getUTCMinutes()) + ":" + Pad2(local.getUTCSeconds());
}
function FormatFraction(fraction, count, trimTrailingZeros) {
  let text = Pad7(fraction);
  if (count < 7)
    text = text.substring(0, 0 + count);
  if (!trimTrailingZeros)
    return text;
  while (text.length > 0 && _5ad63706a889c294(text, text.length - 1 | 0).charCodeAt(0) === "0".charCodeAt(0))
    text = text.substring(0, 0 + (text.length - 1 | 0));
  return text;
}
function FormatCustomToken(instance, token, count, locale, dateSeparator, timeSeparator) {
  let local = GetOffsetLocalDate(instance);
  let year = local.getUTCFullYear();
  let month = local.getUTCMonth() + 1;
  let day = local.getUTCDate();
  let hour = local.getUTCHours();
  let hour12 = (($dividend, $divisor) => ($nonzero => {
    {
      if ($nonzero === 0)
        throw new Error("DivideByZeroException");
      if ($dividend === -2147483648 && $nonzero === -1)
        throw new Error("OverflowException");
    }
    return $dividend % $divisor + 0;
  })($divisor))(hour, 12);
  if (hour12 === 0)
    hour12 = 12;
  let minute = local.getUTCMinutes();
  let second = local.getUTCSeconds();
  let fraction = BigInt(local.getUTCMilliseconds()) * get_TicksPerMillisecond() + instance.utcSubMillisecondTicks;
  switch (token) {
    case "y":
      if (count === 2)
        return Pad2((($dividend, $divisor) => ($nonzero => {
          {
            if ($nonzero === 0)
              throw new Error("DivideByZeroException");
            if ($dividend === -2147483648 && $nonzero === -1)
              throw new Error("OverflowException");
          }
          return $dividend % $divisor + 0;
        })($divisor))(year, 100));
      return PadLeft(year.toString(), count < 4 ? 4 : count);
    case "M":
      if (count === 1)
        return month.toString();
      if (count === 2)
        return Pad2(month);
      if (count === 3)
        return GetLocalizedMonthName(locale, month, true);
      return GetLocalizedMonthName(locale, month, false);
    case "d":
      if (count === 1)
        return day.toString();
      if (count === 2)
        return Pad2(day);
      if (count === 3)
        return GetLocalizedDayName(locale, local.getUTCDay(), true);
      return GetLocalizedDayName(locale, local.getUTCDay(), false);
    case "H":
      return count === 1 ? hour.toString() : Pad2(hour);
    case "h":
      return count === 1 ? hour12.toString() : Pad2(hour12);
    case "m":
      return count === 1 ? minute.toString() : Pad2(minute);
    case "s":
      return count === 1 ? second.toString() : Pad2(second);
    case "t":
      let dayPeriod = GetLocalizedDayPeriod(local, locale);
      return count === 1 ? dayPeriod.substring(0, 0 + 1) : dayPeriod;
    case "f":
      return FormatFraction(fraction, count, false);
    case "F":
      return FormatFraction(fraction, count, true);
    case "z":
      return FormatOffsetTicks(instance.offsetTicks, count);
    case "K":
      return FormatOffsetTicks(instance.offsetTicks, 3);
    case ":":
      return timeSeparator;
    case "/":
      return dateSeparator;
    default:
      let text = "";
      for (let j = 0; j < count; j = j + 1 | 0)
        text += token;
      return text;
  }
}
function FormatCustomDateTimeOffset(instance, format, provider) {
  let locale = GetProviderLocale(provider);
  let dateSeparator = GetDateSeparator(locale);
  let timeSeparator = GetTimeSeparator(locale);
  let text = "";
  for (let i = 0; i < format.length; ) {
    let __pmut$655a82c69dd5dc4ec1316993;
    let token = _5ad63706a889c294(format, i);
    if (token.charCodeAt(0) === "%".charCodeAt(0)) {
      if ((i + 1 | 0) >= format.length || _5ad63706a889c294(format, i + 1 | 0).charCodeAt(0) === "%".charCodeAt(0))
        throw new Error("FormatException: Input string was not in a correct format.");
      text += FormatCustomToken(instance, _5ad63706a889c294(format, i + 1 | 0), 1, locale, dateSeparator, timeSeparator);
      i = i + 2 | 0;
      continue;
    }
    if (token.charCodeAt(0) === "\\".charCodeAt(0)) {
      if ((i + 1 | 0) < format.length)
        text += _5ad63706a889c294(format, i + 1 | 0);
      i = i + 2 | 0;
      continue;
    }
    if (token.charCodeAt(0) === "'".charCodeAt(0) || token.charCodeAt(0) === "\"".charCodeAt(0)) {
      let __pmut$97f4bfb737f1d6f7c500d9e3, __pmut$70544691f3e6251004787c31;
      let quote = token;
      __pmut$97f4bfb737f1d6f7c500d9e3 = i, i = __pmut$97f4bfb737f1d6f7c500d9e3 + 1 | 0, __pmut$97f4bfb737f1d6f7c500d9e3;
      while (i < format.length && _5ad63706a889c294(format, i).charCodeAt(0) !== quote.charCodeAt(0)) {
        let __pmut$46a1169cfa92ee9c80b60020;
        text += _5ad63706a889c294(format, i);
        __pmut$46a1169cfa92ee9c80b60020 = i, i = __pmut$46a1169cfa92ee9c80b60020 + 1 | 0, __pmut$46a1169cfa92ee9c80b60020;
      }
      if (i < format.length)
        __pmut$70544691f3e6251004787c31 = i, i = __pmut$70544691f3e6251004787c31 + 1 | 0, __pmut$70544691f3e6251004787c31;
      continue;
    }
    let count = 1;
    while ((i + count | 0) < format.length && _5ad63706a889c294(format, i + count | 0).charCodeAt(0) === token.charCodeAt(0))
      __pmut$655a82c69dd5dc4ec1316993 = count, count = __pmut$655a82c69dd5dc4ec1316993 + 1 | 0, __pmut$655a82c69dd5dc4ec1316993;
    text += FormatCustomToken(instance, token, count, locale, dateSeparator, timeSeparator);
    i = i + count | 0;
  }
  return text;
}
function FormatDateTimeOffset(instance, format, formatProvider) {
  if (format === null || format.length === 0)
    return FormatGeneralDateTimeOffset(instance, true, true, formatProvider);
  if (format.length === 1) {
    switch (_5ad63706a889c294(format, 0)) {
      case "f":
        return FormatFullDateTime(instance, false, formatProvider);
      case "F":
        return FormatFullDateTime(instance, true, formatProvider);
      case "M":
      case "m":
        return FormatMonthDay(instance, formatProvider);
      case "O":
      case "o":
        return instance.toString();
      case "G":
        return FormatGeneralDateTimeOffset(instance, true, false, formatProvider);
      case "g":
        return FormatGeneralDateTimeOffset(instance, false, false, formatProvider);
      case "R":
      case "r":
        return FormatRfc1123DateTimeOffset(instance);
      case "d":
        return FormatShortDate(instance, formatProvider);
      case "D":
        return FormatLongDate(instance, formatProvider);
      case "t":
        return FormatTime(instance, false, formatProvider);
      case "T":
        return FormatTime(instance, true, formatProvider);
      case "s":
        return FormatSortableDateTimeOffset(instance);
      case "u":
        return FormatUniversalSortableDateTimeOffset(instance);
      case "Y":
      case "y":
        return FormatYearMonth(instance, formatProvider);
      default:
        if (IsAsciiLetter(_5ad63706a889c294(format, 0)))
          throw new Error("FormatException: Input string was not in a correct format.");
        break;
    }
  }
  return FormatCustomDateTimeOffset(instance, format, formatProvider);
}
function HasUtcSuffix(input) {
  return input.endsWith("Z") || input.endsWith("z");
}
function HasExplicitOffset(input) {
  let timeIndex = input.lastIndexOf("T");
  let spaceIndex = input.lastIndexOf(" ");
  if (spaceIndex > timeIndex)
    timeIndex = spaceIndex;
  if (input.length >= 6) {
    let signIndex = input.length - 6 | 0;
    let sign = _5ad63706a889c294(input, signIndex);
    if ((sign.charCodeAt(0) === "+".charCodeAt(0) || sign.charCodeAt(0) === "-".charCodeAt(0)) && _5ad63706a889c294(input, input.length - 3 | 0).charCodeAt(0) === ":".charCodeAt(0) && signIndex > timeIndex)
      return true;
  }
  if (input.length >= 5) {
    let signIndex = input.length - 5 | 0;
    let sign = _5ad63706a889c294(input, signIndex);
    if ((sign.charCodeAt(0) === "+".charCodeAt(0) || sign.charCodeAt(0) === "-".charCodeAt(0)) && signIndex > timeIndex)
      return true;
  }
  if (input.length >= 3) {
    let signIndex = input.length - 3 | 0;
    let sign = _5ad63706a889c294(input, signIndex);
    if ((sign.charCodeAt(0) === "+".charCodeAt(0) || sign.charCodeAt(0) === "-".charCodeAt(0)) && signIndex > timeIndex)
      return true;
  }
  return false;
}
function IsAsciiDigit(value) {
  return value.charCodeAt(0) >= "0".charCodeAt(0) && value.charCodeAt(0) <= "9".charCodeAt(0);
}
function TryParseTwoDigits(text, start, value) {
  value = 0;
  if (start < 0 || (start + 2 | 0) > text.length)
    return [false, value];
  if (!IsAsciiDigit(_5ad63706a889c294(text, start)) || !IsAsciiDigit(_5ad63706a889c294(text, start + 1 | 0)))
    return [false, value];
  value = Number(text.substring(start, start + 2));
  return [true, value];
}
function TryParseIsoDate(text, year, month, day) {
  year = 0;
  month = 0;
  day = 0;
  if (text.length !== 10 || _5ad63706a889c294(text, 4).charCodeAt(0) !== "-".charCodeAt(0) || _5ad63706a889c294(text, 7).charCodeAt(0) !== "-".charCodeAt(0))
    return [false, year, month, day];
  for (let i = 0; i < text.length; i = i + 1 | 0) {
    if (i === 4 || i === 7)
      continue;
    if (!IsAsciiDigit(_5ad63706a889c294(text, i)))
      return [false, year, month, day];
  }
  year = Number(text.substring(0, 0 + 4));
  month = Number(text.substring(5, 5 + 2));
  day = Number(text.substring(8, 8 + 2));
  if (year < 1 || year > 9999 || month < 1 || month > 12)
    return [false, year, month, day];
  let daysInMonth = GetDaysInMonth(year, month);
  return [day >= 1 && day <= daysInMonth, year, month, day];
}
function HasIsoDatePrefix(text) {
  return text.length >= 10 && _5ad63706a889c294(text, 4).charCodeAt(0) === "-".charCodeAt(0) && _5ad63706a889c294(text, 7).charCodeAt(0) === "-".charCodeAt(0) && IsAsciiDigit(_5ad63706a889c294(text, 0)) && IsAsciiDigit(_5ad63706a889c294(text, 1)) && IsAsciiDigit(_5ad63706a889c294(text, 2)) && IsAsciiDigit(_5ad63706a889c294(text, 3)) && IsAsciiDigit(_5ad63706a889c294(text, 5)) && IsAsciiDigit(_5ad63706a889c294(text, 6)) && IsAsciiDigit(_5ad63706a889c294(text, 8)) && IsAsciiDigit(_5ad63706a889c294(text, 9));
}
function TryParseIsoDateTime(text, year, month, day, hour, minute, second, millisecond, subMillisecondTicks, hasExplicitOffset, offsetTicks) {
  let parsedYear, parsedMonth, parsedDay, __ref$a064879d4c5aa2ab160ab327, __ref$5f81a7a17ce37bdd94b1b17c, __ref$b3f4e7d696533b6c7be9bdf8;
  year = 0;
  month = 0;
  day = 0;
  hour = 0;
  minute = 0;
  second = 0;
  millisecond = 0;
  subMillisecondTicks = get_ZeroTicks();
  hasExplicitOffset = false;
  offsetTicks = get_ZeroTicks();
  if (text.length < 16)
    return [
      false,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  let hasDate = (__ref$a064879d4c5aa2ab160ab327 = TryParseIsoDate(text.substring(0, 0 + 10), undefined, undefined, undefined), parsedYear = __ref$a064879d4c5aa2ab160ab327[1], parsedMonth = __ref$a064879d4c5aa2ab160ab327[2], parsedDay = __ref$a064879d4c5aa2ab160ab327[3], __ref$a064879d4c5aa2ab160ab327[0]);
  year = parsedYear;
  month = parsedMonth;
  day = parsedDay;
  if (!hasDate)
    return [
      false,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  let separator = _5ad63706a889c294(text, 10);
  if (separator.charCodeAt(0) !== "T".charCodeAt(0) && separator.charCodeAt(0) !== " ".charCodeAt(0))
    return [
      false,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  if (!(__ref$5f81a7a17ce37bdd94b1b17c = TryParseTwoDigits(text, 11, undefined), hour = __ref$5f81a7a17ce37bdd94b1b17c[1], __ref$5f81a7a17ce37bdd94b1b17c[0]) || _5ad63706a889c294(text, 13).charCodeAt(0) !== ":".charCodeAt(0) || !(__ref$b3f4e7d696533b6c7be9bdf8 = TryParseTwoDigits(text, 14, undefined), minute = __ref$b3f4e7d696533b6c7be9bdf8[1], __ref$b3f4e7d696533b6c7be9bdf8[0]))
    return [
      false,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  if (hour > 23 || minute > 59)
    return [
      false,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  let index = 16;
  if (index < text.length && _5ad63706a889c294(text, index).charCodeAt(0) === ":".charCodeAt(0)) {
    let __ref$b0712d9038a77f2e2f4547b2;
    if (!(__ref$b0712d9038a77f2e2f4547b2 = TryParseTwoDigits(text, index + 1 | 0, undefined), second = __ref$b0712d9038a77f2e2f4547b2[1], __ref$b0712d9038a77f2e2f4547b2[0]))
      return [
        false,
        year,
        month,
        day,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
    if (second > 59)
      return [
        false,
        year,
        month,
        day,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
    index = index + 3 | 0;
  }
  if (index < text.length && _5ad63706a889c294(text, index).charCodeAt(0) === ".".charCodeAt(0)) {
    let __pmut$dfefd0ed08b8eac1d7c57279, __pmut$e6fe6201e0f0352539b7a164;
    __pmut$dfefd0ed08b8eac1d7c57279 = index, index = __pmut$dfefd0ed08b8eac1d7c57279 + 1 | 0, __pmut$dfefd0ed08b8eac1d7c57279;
    let fractionStart = index;
    while (index < text.length && IsAsciiDigit(_5ad63706a889c294(text, index)))
      __pmut$e6fe6201e0f0352539b7a164 = index, index = __pmut$e6fe6201e0f0352539b7a164 + 1 | 0, __pmut$e6fe6201e0f0352539b7a164;
    let digits = text.substring(fractionStart, fractionStart + (index - fractionStart | 0));
    if (digits.length === 0 || digits.length > 7)
      return [
        false,
        year,
        month,
        day,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
    while (digits.length < 7)
      digits += "0";
    millisecond = Number(digits.substring(0, 0 + 3));
    subMillisecondTicks = BigInt(digits.substring(3, 3 + 4));
  }
  if (index === text.length)
    return [
      true,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  hasExplicitOffset = true;
  if (index === (text.length - 1 | 0) && (_5ad63706a889c294(text, index).charCodeAt(0) === "Z".charCodeAt(0) || _5ad63706a889c294(text, index).charCodeAt(0) === "z".charCodeAt(0)))
    return [
      true,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  let sign = _5ad63706a889c294(text, index);
  if (sign.charCodeAt(0) !== "+".charCodeAt(0) && sign.charCodeAt(0) !== "-".charCodeAt(0))
    return [
      false,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  let remaining = (text.length - index | 0) - 1 | 0;
  let offsetHours;
  let offsetMinutes;
  if (remaining === 2) {
    let __ref$45ac6dc5d851e643f3b1f259;
    if (!(__ref$45ac6dc5d851e643f3b1f259 = TryParseTwoDigits(text, index + 1 | 0, undefined), offsetHours = __ref$45ac6dc5d851e643f3b1f259[1], __ref$45ac6dc5d851e643f3b1f259[0]))
      return [
        false,
        year,
        month,
        day,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
    offsetMinutes = 0;
  }
  else if (remaining === 4) {
    let __ref$45ac6dc5d851e643f3b1f259, __ref$9065c7b01231d5480e25979d;
    if (!(__ref$45ac6dc5d851e643f3b1f259 = TryParseTwoDigits(text, index + 1 | 0, undefined), offsetHours = __ref$45ac6dc5d851e643f3b1f259[1], __ref$45ac6dc5d851e643f3b1f259[0]) || !(__ref$9065c7b01231d5480e25979d = TryParseTwoDigits(text, index + 3 | 0, undefined), offsetMinutes = __ref$9065c7b01231d5480e25979d[1], __ref$9065c7b01231d5480e25979d[0]))
      return [
        false,
        year,
        month,
        day,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
  }
  else if (remaining === 5 && _5ad63706a889c294(text, index + 3 | 0).charCodeAt(0) === ":".charCodeAt(0)) {
    let __ref$45ac6dc5d851e643f3b1f259, __ref$f5135326cd01421657f9bfb6;
    if (!(__ref$45ac6dc5d851e643f3b1f259 = TryParseTwoDigits(text, index + 1 | 0, undefined), offsetHours = __ref$45ac6dc5d851e643f3b1f259[1], __ref$45ac6dc5d851e643f3b1f259[0]) || !(__ref$f5135326cd01421657f9bfb6 = TryParseTwoDigits(text, index + 4 | 0, undefined), offsetMinutes = __ref$f5135326cd01421657f9bfb6[1], __ref$f5135326cd01421657f9bfb6[0]))
      return [
        false,
        year,
        month,
        day,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
  }
  else {
    return [
      false,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  }
  if (offsetHours > 14 || offsetMinutes > 59 || offsetHours === 14 && offsetMinutes !== 0)
    return [
      false,
      year,
      month,
      day,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  offsetTicks = BigInt(offsetHours * 60 + offsetMinutes) * get_OffsetMinuteTicks();
  if (sign.charCodeAt(0) === "-".charCodeAt(0))
    offsetTicks = -offsetTicks;
  return [
    true,
    year,
    month,
    day,
    hour,
    minute,
    second,
    millisecond,
    subMillisecondTicks,
    hasExplicitOffset,
    offsetTicks
  ];
}
function TryParseTimeOnly(text, hour, minute, second, millisecond, subMillisecondTicks, hasExplicitOffset, offsetTicks) {
  let __ref$90886cbf61967e16d54174b9, __ref$15e35c430c9c5eaae8398cdc;
  hour = 0;
  minute = 0;
  second = 0;
  millisecond = 0;
  subMillisecondTicks = get_ZeroTicks();
  hasExplicitOffset = false;
  offsetTicks = get_ZeroTicks();
  if (text.length < 5)
    return [
      false,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  if (!(__ref$90886cbf61967e16d54174b9 = TryParseTwoDigits(text, 0, undefined), hour = __ref$90886cbf61967e16d54174b9[1], __ref$90886cbf61967e16d54174b9[0]) || _5ad63706a889c294(text, 2).charCodeAt(0) !== ":".charCodeAt(0) || !(__ref$15e35c430c9c5eaae8398cdc = TryParseTwoDigits(text, 3, undefined), minute = __ref$15e35c430c9c5eaae8398cdc[1], __ref$15e35c430c9c5eaae8398cdc[0]))
    return [
      false,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  if (hour > 23 || minute > 59)
    return [
      false,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  let index = 5;
  if (index < text.length && _5ad63706a889c294(text, index).charCodeAt(0) === ":".charCodeAt(0)) {
    let __ref$a82d69fc172432207c814445;
    if (!(__ref$a82d69fc172432207c814445 = TryParseTwoDigits(text, index + 1 | 0, undefined), second = __ref$a82d69fc172432207c814445[1], __ref$a82d69fc172432207c814445[0]))
      return [
        false,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
    if (second > 59)
      return [
        false,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
    index = index + 3 | 0;
  }
  if (index < text.length && _5ad63706a889c294(text, index).charCodeAt(0) === ".".charCodeAt(0)) {
    let __pmut$01bedf324a03fc7e7cb85f87, __pmut$324e73aee0418d4876c8049f;
    __pmut$01bedf324a03fc7e7cb85f87 = index, index = __pmut$01bedf324a03fc7e7cb85f87 + 1 | 0, __pmut$01bedf324a03fc7e7cb85f87;
    let fractionStart = index;
    while (index < text.length && IsAsciiDigit(_5ad63706a889c294(text, index)))
      __pmut$324e73aee0418d4876c8049f = index, index = __pmut$324e73aee0418d4876c8049f + 1 | 0, __pmut$324e73aee0418d4876c8049f;
    let digits = text.substring(fractionStart, fractionStart + (index - fractionStart | 0));
    if (digits.length === 0 || digits.length > 7)
      return [
        false,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
    while (digits.length < 7)
      digits += "0";
    millisecond = Number(digits.substring(0, 0 + 3));
    subMillisecondTicks = BigInt(digits.substring(3, 3 + 4));
  }
  if (index === text.length)
    return [
      true,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  hasExplicitOffset = true;
  if (index === (text.length - 1 | 0) && (_5ad63706a889c294(text, index).charCodeAt(0) === "Z".charCodeAt(0) || _5ad63706a889c294(text, index).charCodeAt(0) === "z".charCodeAt(0)))
    return [
      true,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  let sign = _5ad63706a889c294(text, index);
  if (sign.charCodeAt(0) !== "+".charCodeAt(0) && sign.charCodeAt(0) !== "-".charCodeAt(0))
    return [
      false,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  let remaining = (text.length - index | 0) - 1 | 0;
  let offsetHours;
  let offsetMinutes;
  if (remaining === 2) {
    let __ref$1a8ee98553f465664be8143a;
    if (!(__ref$1a8ee98553f465664be8143a = TryParseTwoDigits(text, index + 1 | 0, undefined), offsetHours = __ref$1a8ee98553f465664be8143a[1], __ref$1a8ee98553f465664be8143a[0]))
      return [
        false,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
    offsetMinutes = 0;
  }
  else if (remaining === 4) {
    let __ref$1a8ee98553f465664be8143a, __ref$936b05d06b8dc7f6a40ec419;
    if (!(__ref$1a8ee98553f465664be8143a = TryParseTwoDigits(text, index + 1 | 0, undefined), offsetHours = __ref$1a8ee98553f465664be8143a[1], __ref$1a8ee98553f465664be8143a[0]) || !(__ref$936b05d06b8dc7f6a40ec419 = TryParseTwoDigits(text, index + 3 | 0, undefined), offsetMinutes = __ref$936b05d06b8dc7f6a40ec419[1], __ref$936b05d06b8dc7f6a40ec419[0]))
      return [
        false,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
  }
  else if (remaining === 5 && _5ad63706a889c294(text, index + 3 | 0).charCodeAt(0) === ":".charCodeAt(0)) {
    let __ref$1a8ee98553f465664be8143a, __ref$2096f33b6cfd03658ac6d480;
    if (!(__ref$1a8ee98553f465664be8143a = TryParseTwoDigits(text, index + 1 | 0, undefined), offsetHours = __ref$1a8ee98553f465664be8143a[1], __ref$1a8ee98553f465664be8143a[0]) || !(__ref$2096f33b6cfd03658ac6d480 = TryParseTwoDigits(text, index + 4 | 0, undefined), offsetMinutes = __ref$2096f33b6cfd03658ac6d480[1], __ref$2096f33b6cfd03658ac6d480[0]))
      return [
        false,
        hour,
        minute,
        second,
        millisecond,
        subMillisecondTicks,
        hasExplicitOffset,
        offsetTicks
      ];
  }
  else {
    return [
      false,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  }
  if (offsetHours > 14 || offsetMinutes > 59 || offsetHours === 14 && offsetMinutes !== 0)
    return [
      false,
      hour,
      minute,
      second,
      millisecond,
      subMillisecondTicks,
      hasExplicitOffset,
      offsetTicks
    ];
  offsetTicks = BigInt(offsetHours * 60 + offsetMinutes) * get_OffsetMinuteTicks();
  if (sign.charCodeAt(0) === "-".charCodeAt(0))
    offsetTicks = -offsetTicks;
  return [
    true,
    hour,
    minute,
    second,
    millisecond,
    subMillisecondTicks,
    hasExplicitOffset,
    offsetTicks
  ];
}
function CreateAddUnitTicks(value, ticksPerUnit) {
  if (IsNaNCore(value))
    throw new Error("ArgumentException: Value cannot be NaN.");
  if (!IsFiniteCore(value))
    throw new Error("ArgumentOutOfRangeException: Value must be finite.");
  let maxUnitCount = Number(get_MaxDateTimeTicks()) / Number(ticksPerUnit);
  if (Math.abs(value) > maxUnitCount)
    throw new Error("ArgumentOutOfRangeException: Value is outside the supported DateTimeOffset range.");
  let integralPart = Math.trunc(value);
  let fractionalPart = value - integralPart;
  return BigInt(integralPart) * ticksPerUnit + BigInt(Math.trunc(fractionalPart * Number(ticksPerUnit)));
}
function GetDateTimeStylesValue(styles) {
  return Number(styles | 0);
}
function ValidateDateTimeStyles(styles) {
  if (styles < 0 || Math.floor(styles) !== styles || (styles & ~get_AllowedDateTimeStylesMask()) !== 0)
    throw new Error("ArgumentException: Invalid DateTimeStyles value.");
  if ((styles & get_DateTimeStylesNoCurrentDateDefault()) !== 0)
    throw new Error("ArgumentException: NoCurrentDateDefault is not allowed when parsing DateTimeOffset.");
  let hasAssumeLocal = (styles & get_DateTimeStylesAssumeLocal()) !== 0;
  let hasAssumeUniversal = (styles & get_DateTimeStylesAssumeUniversal()) !== 0;
  if (hasAssumeLocal && hasAssumeUniversal)
    throw new Error("ArgumentException: AssumeLocal and AssumeUniversal cannot both be set.");
}
function ApplyDateTimeStyles(value, input, styles) {
  let styleValue = GetDateTimeStylesValue(styles);
  ValidateDateTimeStyles(styleValue);
  let text = input.trim();
  let hasExplicitZone = HasUtcSuffix(text) || HasExplicitOffset(text);
  let adjustToUniversal = (styleValue & get_DateTimeStylesAdjustToUniversal()) !== 0;
  let assumeUniversal = (styleValue & get_DateTimeStylesAssumeUniversal()) !== 0;
  let result = value;
  if (!hasExplicitZone && assumeUniversal)
    result = CreateFromUtcTicks(GetTicks(value), get_ZeroTicks());
  if (adjustToUniversal)
    return CreateFromUtcTicks(GetUtcTicks(result), get_ZeroTicks());
  return result;
}
function ResolveParsedOffsetTicks(input, parsedDate) {
  let timeIndex = input.lastIndexOf("T");
  let spaceIndex = input.lastIndexOf(" ");
  if (spaceIndex > timeIndex)
    timeIndex = spaceIndex;
  if (input.endsWith("Z") || input.endsWith("z"))
    return get_ZeroTicks();
  if (input.length >= 6) {
    let signIndex = input.length - 6 | 0;
    let sign = _5ad63706a889c294(input, signIndex);
    if ((sign.charCodeAt(0) === "+".charCodeAt(0) || sign.charCodeAt(0) === "-".charCodeAt(0)) && _5ad63706a889c294(input, input.length - 3 | 0).charCodeAt(0) === ":".charCodeAt(0)) {
      let hours = Number(((__jz_arg0, __jz_arg1, __jz_arg2) => __jz_arg0.substring(__jz_arg1, __jz_arg1 + __jz_arg2))(input, input.length - 5 | 0, 2));
      let minutes = Number(((__jz_arg0, __jz_arg1, __jz_arg2) => __jz_arg0.substring(__jz_arg1, __jz_arg1 + __jz_arg2))(input, input.length - 2 | 0, 2));
      if (signIndex > timeIndex && !isNaN(hours) && !isNaN(minutes) && minutes >= 0 && minutes < 60) {
        let ticks = BigInt(hours * 60 + minutes) * get_OffsetMinuteTicks();
        return sign.charCodeAt(0) === "-".charCodeAt(0) ? -ticks : ticks;
      }
    }
  }
  if (input.length >= 5) {
    let signIndex = input.length - 5 | 0;
    let sign = _5ad63706a889c294(input, signIndex);
    if (sign.charCodeAt(0) === "+".charCodeAt(0) || sign.charCodeAt(0) === "-".charCodeAt(0)) {
      let hours = Number(((__jz_arg0, __jz_arg1, __jz_arg2) => __jz_arg0.substring(__jz_arg1, __jz_arg1 + __jz_arg2))(input, input.length - 4 | 0, 2));
      let minutes = Number(((__jz_arg0, __jz_arg1, __jz_arg2) => __jz_arg0.substring(__jz_arg1, __jz_arg1 + __jz_arg2))(input, input.length - 2 | 0, 2));
      if (signIndex > timeIndex && !isNaN(hours) && !isNaN(minutes) && minutes >= 0 && minutes < 60) {
        let ticks = BigInt(hours * 60 + minutes) * get_OffsetMinuteTicks();
        return sign.charCodeAt(0) === "-".charCodeAt(0) ? -ticks : ticks;
      }
    }
  }
  if (input.length >= 3) {
    let signIndex = input.length - 3 | 0;
    let sign = _5ad63706a889c294(input, signIndex);
    if (sign.charCodeAt(0) === "+".charCodeAt(0) || sign.charCodeAt(0) === "-".charCodeAt(0)) {
      let hours = Number(((__jz_arg0, __jz_arg1, __jz_arg2) => __jz_arg0.substring(__jz_arg1, __jz_arg1 + __jz_arg2))(input, input.length - 2 | 0, 2));
      if (signIndex > timeIndex && !isNaN(hours)) {
        let ticks = BigInt(hours * 60) * get_OffsetMinuteTicks();
        return sign.charCodeAt(0) === "-".charCodeAt(0) ? -ticks : ticks;
      }
    }
  }
  return BigInt(-parsedDate.getTimezoneOffset() | 0) * get_OffsetMinuteTicks();
}
function ExtractSubMillisecondTicks(input) {
  let timeIndex = input.lastIndexOf("T");
  let spaceIndex = input.lastIndexOf(" ");
  if (spaceIndex > timeIndex)
    timeIndex = spaceIndex;
  let fractionIndex = input.indexOf(".", timeIndex + 1 | 0);
  if (fractionIndex < 0)
    return get_ZeroTicks();
  let end = input.length;
  for (let i = fractionIndex + 1 | 0; i < input.length; i = i + 1 | 0) {
    let c = _5ad63706a889c294(input, i);
    if (c.charCodeAt(0) < "0".charCodeAt(0) || c.charCodeAt(0) > "9".charCodeAt(0)) {
      end = i;
      break;
    }
  }
  let digits = ((__jz_arg0, __jz_arg1, __jz_arg2) => __jz_arg0.substring(__jz_arg1, __jz_arg1 + __jz_arg2))(input, fractionIndex + 1 | 0, (end - fractionIndex | 0) - 1 | 0);
  if (digits.length === 0 || digits.length > 7)
    throw new Error(`FormatException: String '${input ?? ""}' was not recognized as a valid DateTimeOffset.`);
  while (digits.length < 7)
    digits += "0";
  return BigInt(digits.substring(3, 3 + 4));
}
function FloorDiv(value, divisor) {
  let quotient = value / divisor;
  let remainder = value % divisor;
  if (remainder < get_ZeroTicks())
    return quotient - BigInt(1);
  return quotient;
}
function ParseCore(input) {
  let timeHour, timeMinute, timeSecond, timeMillisecond, timeSubMillisecondTicks, timeHasExplicitOffset, timeOffsetTicks, __ref$ea6771b7631b140385c4abeb, year, month, day, __ref$657cba84c4bb2d090f03be92, hour, minute, second, millisecond, subMillisecondTicks, hasExplicitOffset, offsetTicks, __ref$2268e00158b7740c6546f358;
  let s = input.trim();
  if (s.length === 0)
    throw new Error("FormatException: String was not recognized as a valid DateTimeOffset.");
  if (__ref$ea6771b7631b140385c4abeb = TryParseTimeOnly(s, undefined, undefined, undefined, undefined, undefined, undefined, undefined), timeHour = __ref$ea6771b7631b140385c4abeb[1], timeMinute = __ref$ea6771b7631b140385c4abeb[2], timeSecond = __ref$ea6771b7631b140385c4abeb[3], timeMillisecond = __ref$ea6771b7631b140385c4abeb[4], timeSubMillisecondTicks = __ref$ea6771b7631b140385c4abeb[5], timeHasExplicitOffset = __ref$ea6771b7631b140385c4abeb[6], timeOffsetTicks = __ref$ea6771b7631b140385c4abeb[7], __ref$ea6771b7631b140385c4abeb[0]) {
    let now = new Date;
    let currentYear = now.getFullYear();
    let currentMonth = now.getMonth() + 1;
    let currentDay = now.getDate();
    if (!timeHasExplicitOffset) {
      let localDateTime = CreateLocalDateTime(currentYear, currentMonth, currentDay, timeHour, timeMinute, timeSecond, timeMillisecond);
      let localOffsetTicks = BigInt(-localDateTime.getTimezoneOffset() | 0) * get_OffsetMinuteTicks();
      let utcTicks = BigInt(localDateTime.getTime()) * get_TicksPerMillisecond() + timeSubMillisecondTicks + get_UnixEpochTicks();
      return CreateFromUtcTicks(utcTicks, localOffsetTicks);
    }
    let localTicks = CreateLocalTicks(currentYear, currentMonth, currentDay, timeHour, timeMinute, timeSecond, timeMillisecond) + timeSubMillisecondTicks;
    return CreateFromUtcTicks(localTicks - timeOffsetTicks, timeOffsetTicks);
  }
  if (__ref$657cba84c4bb2d090f03be92 = TryParseIsoDate(s, undefined, undefined, undefined), year = __ref$657cba84c4bb2d090f03be92[1], month = __ref$657cba84c4bb2d090f03be92[2], day = __ref$657cba84c4bb2d090f03be92[3], __ref$657cba84c4bb2d090f03be92[0]) {
    let date = CreateLocalDate(year, month, day);
    let utcTicks = BigInt(date.getTime()) * get_TicksPerMillisecond() + get_UnixEpochTicks();
    return CreateWithLocalOffset_7936bc6a8d621f87(utcTicks);
  }
  if (__ref$2268e00158b7740c6546f358 = TryParseIsoDateTime(s, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined), year = __ref$2268e00158b7740c6546f358[1], month = __ref$2268e00158b7740c6546f358[2], day = __ref$2268e00158b7740c6546f358[3], hour = __ref$2268e00158b7740c6546f358[4], minute = __ref$2268e00158b7740c6546f358[5], second = __ref$2268e00158b7740c6546f358[6], millisecond = __ref$2268e00158b7740c6546f358[7], subMillisecondTicks = __ref$2268e00158b7740c6546f358[8], hasExplicitOffset = __ref$2268e00158b7740c6546f358[9], offsetTicks = __ref$2268e00158b7740c6546f358[10], __ref$2268e00158b7740c6546f358[0]) {
    if (!hasExplicitOffset) {
      let localDateTime = CreateLocalDateTime(year, month, day, hour, minute, second, millisecond);
      let localOffsetTicks = BigInt(-localDateTime.getTimezoneOffset() | 0) * get_OffsetMinuteTicks();
      let utcTicks = BigInt(localDateTime.getTime()) * get_TicksPerMillisecond() + subMillisecondTicks + get_UnixEpochTicks();
      return CreateFromUtcTicks(utcTicks, localOffsetTicks);
    }
    let localTicks = CreateLocalTicks(year, month, day, hour, minute, second, millisecond) + subMillisecondTicks;
    return CreateFromUtcTicks(localTicks - offsetTicks, offsetTicks);
  }
  if (HasIsoDatePrefix(s))
    throw new Error(`FormatException: String '${input ?? ""}' was not recognized as a valid DateTimeOffset.`);
  let parsed = new Date(s);
  if (isNaN(parsed.getTime()))
    throw new Error(`FormatException: String '${input ?? ""}' was not recognized as a valid DateTimeOffset.`);
  let resolvedOffsetTicks = ResolveParsedOffsetTicks(s, parsed);
  if (resolvedOffsetTicks < -get_MaxOffsetTicks() || resolvedOffsetTicks > get_MaxOffsetTicks())
    throw new Error(`FormatException: String '${input ?? ""}' was not recognized as a valid DateTimeOffset.`);
  let parsedSubMillisecondTicks = ExtractSubMillisecondTicks(s);
  return CreateFromUtcTicks(BigInt(parsed.getTime()) * get_TicksPerMillisecond() + parsedSubMillisecondTicks + get_UnixEpochTicks(), resolvedOffsetTicks);
}
/*jazor:clr-member static readonly System.DateTimeOffset.MinValue*/
export function _77107f0c23675b69() {
  return CreateDefaultDateTimeOffset();
}
/*jazor:clr-member static readonly System.DateTimeOffset.MaxValue*/
export function _d45d439f0b97ae0e() {
  return CreateDateTimeOffset_f442cad46b92b9e6(new Date(253402300799999), get_ZeroTicks(), BigInt("9999"));
}
/*jazor:clr-member static readonly System.DateTimeOffset.UnixEpoch*/
export function _087cabaedc1b5cc2() {
  return CreateDateTimeOffset_f2ff91c46d03d8b1(new Date(0), get_ZeroTicks());
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset()*/
export function _12b4f3f1dc14bea9() {
  return CreateDefaultDateTimeOffset();
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset(long, System.TimeSpan)*/
export function _1e9c5d2a64e6d41d(ticks, offset) {
  ValidateOffset(offset);
  return CreateFromUtcTicks(ticks - offset.ticks, offset.ticks);
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset(System.DateTime)*/
export function _7adf69a53659433a(dateTime) {
  if (dateTime.kind === get_DateTimeKindUtc())
    return CreateFromUtcTicks(GetDateTimeInstantTicks(dateTime), get_ZeroTicks());
  let instantTicks = GetDateTimeInstantTicks(dateTime);
  return CreateWithLocalOffset_7936bc6a8d621f87(instantTicks);
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset(System.DateTime, System.TimeSpan)*/
export function _106dabc0cc502aa4(dateTime, offset) {
  ValidateOffset(offset);
  if (dateTime.kind === get_DateTimeKindUtc()) {
    if (offset.ticks !== get_ZeroTicks())
      throw new Error("ArgumentException: The UTC Offset for Utc DateTime instances must be 0.");
    return CreateFromUtcTicks(GetDateTimeInstantTicks(dateTime), get_ZeroTicks());
  }
  if (dateTime.kind === get_DateTimeKindLocal()) {
    let expectedOffset = BigInt(-dateTime.date.getTimezoneOffset() | 0) * get_OffsetMinuteTicks();
    if (expectedOffset !== offset.ticks)
      throw new Error("ArgumentException: The UTC Offset of the local dateTime parameter does not match the offset argument.");
  }
  return CreateFromUtcTicks(GetDateTimeTicks(dateTime) - offset.ticks, offset.ticks);
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset(System.DateOnly, System.TimeOnly, System.TimeSpan)*/
export function _8f1aab77eeb6f786(date, time, offset) {
  ValidateOffset(offset);
  let localTicks = CreateLocalTicks(date.year, date.month, date.day, 0, 0, 0, 0) + time.ticks;
  return CreateFromUtcTicks(localTicks - offset.ticks, offset.ticks);
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset(int, int, int, int, int, int, System.TimeSpan)*/
export function _d90dce0e1d2f06e4(year, month, day, hour, minute, second, offset) {
  ValidateOffset(offset);
  let localTicks = CreateLocalTicks(year, month, day, hour, minute, second, 0);
  return CreateFromUtcTicks(localTicks - offset.ticks, offset.ticks);
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset(int, int, int, int, int, int, int, System.TimeSpan)*/
export function _6abaa2b2082f575c(year, month, day, hour, minute, second, millisecond, offset) {
  ValidateOffset(offset);
  let localTicks = CreateLocalTicks(year, month, day, hour, minute, second, millisecond);
  return CreateFromUtcTicks(localTicks - offset.ticks, offset.ticks);
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset(int, int, int, int, int, int, int, System.Globalization.Calendar, System.TimeSpan)*/
export function _61ea80919619bab9(year, month, day, hour, minute, second, millisecond, calendar, offset) {
  RequireGregorianCalendar(calendar);
  return _6abaa2b2082f575c(year, month, day, hour, minute, second, millisecond, offset);
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset(int, int, int, int, int, int, int, int, System.TimeSpan)*/
export function _04123d597aa761a3(year, month, day, hour, minute, second, millisecond, microsecond, offset) {
  ValidateOffset(offset);
  ValidateMicrosecond(microsecond);
  let localTicks = CreateLocalTicks(year, month, day, hour, minute, second, millisecond) + BigInt(microsecond) * BigInt("10");
  return CreateFromUtcTicks(localTicks - offset.ticks, offset.ticks);
}
/*jazor:clr-member System.DateTimeOffset.DateTimeOffset(int, int, int, int, int, int, int, int, System.Globalization.Calendar, System.TimeSpan)*/
export function _d027561c1f6af451(year, month, day, hour, minute, second, millisecond, microsecond, calendar, offset) {
  RequireGregorianCalendar(calendar);
  return _04123d597aa761a3(year, month, day, hour, minute, second, millisecond, microsecond, offset);
}
/*jazor:clr-member static System.DateTimeOffset.UtcNow.get*/
export function _7f444d9ce7391e15() {
  return CreateDateTimeOffset_f2ff91c46d03d8b1(new Date, get_ZeroTicks());
}
/*jazor:clr-member System.DateTimeOffset.DateTime.get*/
export function _2b7dd675863ae961(instance) {
  let localTicks = GetTicks(instance);
  return new JDateTime("$ctor_9eb10cd821441a68", CreateLocalDateTime(Number(_127105b7a40a7665(instance)), Number(_79eb4c93cea58d59(instance)), Number(_ba8df912681fe784(instance)), Number(_b7fc65477ef4df45(instance)), Number(_0fe8054b55f9f1c7(instance)), Number(_822de224fed5bb6b(instance)), Number(_0c1b2675cd7a2faa(instance))), 0, NormalizeSubMillisecondTicks(localTicks));
}
/*jazor:clr-member System.DateTimeOffset.UtcDateTime.get*/
export function _703902cecd7f61dd(instance) {
  let utc = instance.utcDateTime;
  return new JDateTime("$ctor_9eb10cd821441a68", CreateLocalDateTime(utc.getUTCFullYear(), utc.getUTCMonth() + 1, utc.getUTCDate(), utc.getUTCHours(), utc.getUTCMinutes(), utc.getUTCSeconds(), utc.getUTCMilliseconds()), get_DateTimeKindUtc(), instance.utcSubMillisecondTicks);
}
/*jazor:clr-member System.DateTimeOffset.LocalDateTime.get*/
export function _ffbfe7b660ff0527(instance) {
  return new JDateTime("$ctor_9eb10cd821441a68", new Date(instance.utcDateTime.getTime()), get_DateTimeKindLocal(), instance.utcSubMillisecondTicks);
}
/*jazor:clr-member System.DateTimeOffset.ToOffset(System.TimeSpan)*/
export function _d1996f02ed3fa243(instance, offset) {
  ValidateOffset(offset);
  return CreateDateTimeOffset_f442cad46b92b9e6(new Date(instance.utcDateTime.getTime()), offset.ticks, instance.utcSubMillisecondTicks);
}
/*jazor:clr-member System.DateTimeOffset.Date.get*/
export function _d7098a1eabebc945(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  return new JDateTime("$ctor_31a0f1908d992f04", CreateLocalDate(local.getUTCFullYear(), local.getUTCMonth() + 1, local.getUTCDate()), 0);
}
/*jazor:clr-member System.DateTimeOffset.Day.get*/
export function _ba8df912681fe784(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  return local.getUTCDate();
}
/*jazor:clr-member System.DateTimeOffset.DayOfWeek.get*/
export function _17d30a204818ce34(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  return local.getUTCDay() | 0;
}
/*jazor:clr-member System.DateTimeOffset.DayOfYear.get*/
export function _b69ef2b7d0abde1a(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  let start = Date.UTC(local.getUTCFullYear(), 0, 0);
  return Math.floor((local.getTime() - start) / 86400000);
}
/*jazor:clr-member System.DateTimeOffset.Hour.get*/
export function _b7fc65477ef4df45(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  return local.getUTCHours();
}
/*jazor:clr-member System.DateTimeOffset.Millisecond.get*/
export function _0c1b2675cd7a2faa(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  return local.getUTCMilliseconds();
}
/*jazor:clr-member System.DateTimeOffset.Microsecond.get*/
export function _ae3a48995f0953ed(instance) {
  return Number(instance.utcSubMillisecondTicks / BigInt("10") % BigInt(1000));
}
/*jazor:clr-member System.DateTimeOffset.Nanosecond.get*/
export function _f9acef215c7d5168(instance) {
  return Number(instance.utcSubMillisecondTicks % BigInt("10") * BigInt(100));
}
/*jazor:clr-member System.DateTimeOffset.Minute.get*/
export function _0fe8054b55f9f1c7(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  return local.getUTCMinutes();
}
/*jazor:clr-member System.DateTimeOffset.Month.get*/
export function _79eb4c93cea58d59(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  return local.getUTCMonth() + 1;
}
/*jazor:clr-member System.DateTimeOffset.Offset.get*/
export function _2400298964c553b6(instance) {
  return new JTimeSpan(instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.Second.get*/
export function _822de224fed5bb6b(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  return local.getUTCSeconds();
}
/*jazor:clr-member System.DateTimeOffset.Ticks.get*/
export function _584068ab15dcf3c9(instance) {
  return GetTicks(instance);
}
/*jazor:clr-member System.DateTimeOffset.UtcTicks.get*/
export function _056adc0ac251ebd3(instance) {
  return GetUtcTicks(instance);
}
/*jazor:clr-member System.DateTimeOffset.TimeOfDay.get*/
export function _90401f92f6a9141e(instance) {
  let normalized = GetTicks(instance) % BigInt("864000000000");
  return new JTimeSpan(normalized < get_ZeroTicks() ? normalized + BigInt("864000000000") : normalized);
}
/*jazor:clr-member System.DateTimeOffset.Year.get*/
export function _127105b7a40a7665(instance) {
  let local = new Date(instance.utcDateTime.getTime() + Number(instance.offsetTicks) / 10000);
  return local.getUTCFullYear();
}
/*jazor:clr-member System.DateTimeOffset.Add(System.TimeSpan)*/
export function _09a94b0e7945eda6(instance, timeSpan) {
  return CreateFromUtcTicks(GetUtcTicks(instance) + timeSpan.ticks, instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.AddDays(double)*/
export function _7fd735ce2102a3cc(instance, days) {
  return CreateFromUtcTicks(GetUtcTicks(instance) + CreateAddUnitTicks(days, get_TicksPerDay()), instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.AddHours(double)*/
export function _309c83b8a2fbc988(instance, hours) {
  return CreateFromUtcTicks(GetUtcTicks(instance) + CreateAddUnitTicks(hours, get_TicksPerHour()), instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.AddMilliseconds(double)*/
export function _1528b452af6dd41d(instance, milliseconds) {
  return CreateFromUtcTicks(GetUtcTicks(instance) + CreateAddUnitTicks(milliseconds, get_TicksPerMillisecond()), instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.AddMicroseconds(double)*/
export function _4775ccfee8ed671f(instance, microseconds) {
  return CreateFromUtcTicks(GetUtcTicks(instance) + CreateAddUnitTicks(microseconds, get_TicksPerMicrosecond()), instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.AddMinutes(double)*/
export function _97aff1e2f4740394(instance, minutes) {
  return CreateFromUtcTicks(GetUtcTicks(instance) + CreateAddUnitTicks(minutes, get_TicksPerMinute()), instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.AddMonths(int)*/
export function _db8ffdb562d3ac68(instance, months) {
  return AddMonthsCore(instance, months);
}
/*jazor:clr-member System.DateTimeOffset.AddSeconds(double)*/
export function _54a4d6d554458fdb(instance, seconds) {
  return CreateFromUtcTicks(GetUtcTicks(instance) + CreateAddUnitTicks(seconds, get_TicksPerSecond()), instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.AddTicks(long)*/
export function _804f8bd2dc1e9443(instance, ticks) {
  return CreateFromUtcTicks(GetUtcTicks(instance) + ticks, instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.AddYears(int)*/
export function _f4ea4e123d38eaa5(instance, years) {
  EnsureWholeNumber(years, "ArgumentOutOfRangeException: Years value must be a whole number.");
  return AddMonthsCore(instance, years * 12);
}
/*jazor:clr-member static System.DateTimeOffset.Compare(System.DateTimeOffset, System.DateTimeOffset)*/
export function _56ac26a94d0f9bca(first, second) {
  let diff = GetUtcTicks(first) - GetUtcTicks(second);
  if (diff < get_ZeroTicks())
    return -1 | 0;
  if (diff > get_ZeroTicks())
    return 1;
  return 0;
}
/*jazor:clr-member System.DateTimeOffset.CompareTo(System.DateTimeOffset)*/
export function _255c7bf4a2c3c663(instance, other) {
  return _56ac26a94d0f9bca(instance, other);
}
/*jazor:clr-member System.DateTimeOffset.CompareTo(object)*/
export function _f7f499e8872c8e8a(instance, other) {
  if (other === null)
    return 1;
  let value = other instanceof JDateTimeOffset ? other : null;
  if (value === null)
    throw new Error("ArgumentException: Object must be of type DateTimeOffset.");
  return _56ac26a94d0f9bca(instance, value);
}
/*jazor:clr-member override System.DateTimeOffset.Equals(object)*/
export function _fbec90dd4b315acd(instance, obj) {
  let other = obj instanceof JDateTimeOffset ? obj : null;
  if (other === null)
    return false;
  return _5a55745cbe84c163(instance, other);
}
/*jazor:clr-member System.DateTimeOffset.Equals(System.DateTimeOffset)*/
export function _5a55745cbe84c163(instance, other) {
  return GetUtcTicks(instance) === GetUtcTicks(other);
}
/*jazor:clr-member System.DateTimeOffset.EqualsExact(System.DateTimeOffset)*/
export function _d4a929178865b462(instance, other) {
  return GetUtcTicks(instance) === GetUtcTicks(other) && instance.offsetTicks === other.offsetTicks;
}
/*jazor:clr-member static System.DateTimeOffset.Equals(System.DateTimeOffset, System.DateTimeOffset)*/
export function _817d2f7b0e423bec(first, second) {
  return _5a55745cbe84c163(first, second);
}
/*jazor:clr-member static System.DateTimeOffset.FromFileTime(long)*/
export function _1185de87a3489deb(fileTime) {
  if (fileTime < get_ZeroTicks())
    throw new Error("ArgumentOutOfRangeException: File time must be non-negative.");
  return CreateWithLocalOffset_7936bc6a8d621f87(fileTime - get_FileTimeUnixEpochTicks() + get_UnixEpochTicks());
}
/*jazor:clr-member static System.DateTimeOffset.FromUnixTimeSeconds(long)*/
export function _fb7d72712794a2e4(seconds) {
  if (seconds < get_MinUnixTimeSeconds() || seconds > get_MaxUnixTimeSeconds())
    throw new Error("ArgumentOutOfRangeException: Unix time seconds must be within the range of DateTimeOffset.");
  return CreateDateTimeOffset_f2ff91c46d03d8b1(new Date(Number(seconds * BigInt(1000))), get_ZeroTicks());
}
/*jazor:clr-member static System.DateTimeOffset.FromUnixTimeMilliseconds(long)*/
export function _89071e7da78164f5(milliseconds) {
  if (milliseconds < get_MinUnixTimeMilliseconds() || milliseconds > get_MaxUnixTimeMilliseconds())
    throw new Error("ArgumentOutOfRangeException: Unix time milliseconds must be within the range of DateTimeOffset.");
  return CreateDateTimeOffset_f2ff91c46d03d8b1(new Date(Number(milliseconds)), get_ZeroTicks());
}
/*jazor:clr-member override System.DateTimeOffset.GetHashCode()*/
export function _484d626eb36d071d(instance) {
  return GetInt64HashCode(GetUtcTicks(instance));
}
/*jazor:clr-member static System.DateTimeOffset.Parse(string)*/
export function _25187a24d190d864(input) {
  return ParseCore(input);
}
/*jazor:clr-member static System.DateTimeOffset.Parse(string, System.IFormatProvider)*/
export function _fbb732b1255fdd38(input, formatProvider) {
  return ParseCore(input);
}
/*jazor:clr-member static System.DateTimeOffset.Parse(string, System.IFormatProvider, System.Globalization.DateTimeStyles)*/
export function _277a1a2c7845bcdc(input, formatProvider, styles) {
  return ApplyDateTimeStyles(ParseCore(input), input, styles);
}
/*jazor:clr-member static System.DateTimeOffset.Parse(System.ReadOnlySpan<char>, System.IFormatProvider, System.Globalization.DateTimeStyles)*/
export function _948a165174740d96(input, formatProvider, styles) {
  return ApplyDateTimeStyles(ParseCore(input), input, styles);
}
/*jazor:clr-member System.DateTimeOffset.Subtract(System.DateTimeOffset)*/
export function _f1e08916de33ed2a(instance, value) {
  return new JTimeSpan(GetUtcTicks(instance) - GetUtcTicks(value));
}
/*jazor:clr-member System.DateTimeOffset.Subtract(System.TimeSpan)*/
export function _2636ae85f21cd963(instance, value) {
  return CreateFromUtcTicks(GetUtcTicks(instance) - value.ticks, instance.offsetTicks);
}
/*jazor:clr-member System.DateTimeOffset.ToFileTime()*/
export function _d638010bc91ffd47(instance) {
  return GetUtcTicks(instance) - get_UnixEpochTicks() + get_FileTimeUnixEpochTicks();
}
/*jazor:clr-member System.DateTimeOffset.ToUnixTimeSeconds()*/
export function _8bc213443653978d(instance) {
  return FloorDiv(GetUtcTicks(instance) - get_UnixEpochTicks(), BigInt("10000000"));
}
/*jazor:clr-member System.DateTimeOffset.ToUnixTimeMilliseconds()*/
export function _e63166ec11d88ce1(instance) {
  return FloorDiv(GetUtcTicks(instance) - get_UnixEpochTicks(), get_TicksPerMillisecond());
}
/*jazor:clr-member System.DateTimeOffset.ToLocalTime()*/
export function _c45ea6b7c8ed9501(instance) {
  return CreateWithLocalOffset_7936bc6a8d621f87(GetUtcTicks(instance));
}
/*jazor:clr-member override System.DateTimeOffset.ToString()*/
export function _2aaccc10061a3bb0(instance) {
  return FormatDateTimeOffset(instance, null, null);
}
/*jazor:clr-member System.DateTimeOffset.ToString(string)*/
export function _9b46cc87f855c6ba(instance, format) {
  return FormatDateTimeOffset(instance, format, null);
}
/*jazor:clr-member System.DateTimeOffset.ToString(System.IFormatProvider)*/
export function _f0d70d071309b539(instance, formatProvider) {
  return FormatDateTimeOffset(instance, null, formatProvider);
}
/*jazor:clr-member System.DateTimeOffset.ToString(string, System.IFormatProvider)*/
export function _e856edbfd7db0646(instance, format, formatProvider) {
  return FormatDateTimeOffset(instance, format, formatProvider);
}
/*jazor:clr-member System.DateTimeOffset.ToUniversalTime()*/
export function _cbe0bd9bc2e35d83(instance) {
  return CreateDateTimeOffset_f442cad46b92b9e6(new Date(instance.utcDateTime.getTime()), get_ZeroTicks(), instance.utcSubMillisecondTicks);
}
/*jazor:clr-member static System.DateTimeOffset.TryParse(string, out System.DateTimeOffset)*/
export function _2fd90dc37b274014(input, result) {
  if (input === null || input.length === 0)
    return [false, CreateDefaultDateTimeOffset()];
  try {
    return [true, ParseCore(input)];
  } catch {
    return [false, CreateDefaultDateTimeOffset()];
  }
}
/*jazor:clr-member static System.DateTimeOffset.TryParse(System.ReadOnlySpan<char>, out System.DateTimeOffset)*/
export function _c7957aa2e68f8218(input, result) {
  return _2fd90dc37b274014(input, result);
}
/*jazor:clr-member static System.DateTimeOffset.TryParse(string, System.IFormatProvider, System.Globalization.DateTimeStyles, out System.DateTimeOffset)*/
export function _62fe5aa144f2c9e1(input, formatProvider, styles, result) {
  ValidateDateTimeStyles(GetDateTimeStylesValue(styles));
  if (input === null || input.length === 0)
    return [false, CreateDefaultDateTimeOffset()];
  try {
    return [true, ApplyDateTimeStyles(ParseCore(input), input, styles)];
  } catch {
    return [false, CreateDefaultDateTimeOffset()];
  }
}
/*jazor:clr-member static System.DateTimeOffset.TryParse(System.ReadOnlySpan<char>, System.IFormatProvider, System.Globalization.DateTimeStyles, out System.DateTimeOffset)*/
export function _9dd0fca0c6a9a4de(input, formatProvider, styles, result) {
  return _62fe5aa144f2c9e1(input, formatProvider, styles, result);
}
/*jazor:clr-member static System.DateTimeOffset.implicit operator System.DateTimeOffset(System.DateTime)*/
export function _31bbd12ed57f4f76(value) {
  if (value.kind === get_DateTimeKindUtc())
    return CreateFromUtcTicks(GetDateTimeInstantTicks(value), get_ZeroTicks());
  return CreateWithLocalOffset_7936bc6a8d621f87(GetDateTimeInstantTicks(value));
}
/*jazor:clr-member static System.DateTimeOffset.operator +(System.DateTimeOffset, System.TimeSpan)*/
export function _b8dd85346f7718fe(dateTimeOffset, timeSpan) {
  return _09a94b0e7945eda6(dateTimeOffset, timeSpan);
}
/*jazor:clr-member static System.DateTimeOffset.operator -(System.DateTimeOffset, System.TimeSpan)*/
export function _267065e6d921c80f(dateTimeOffset, timeSpan) {
  return _09a94b0e7945eda6(dateTimeOffset, new JTimeSpan(-timeSpan.ticks));
}
/*jazor:clr-member static System.DateTimeOffset.operator -(System.DateTimeOffset, System.DateTimeOffset)*/
export function _d1af541d3a7181e8(left, right) {
  return new JTimeSpan(GetUtcTicks(left) - GetUtcTicks(right));
}
/*jazor:clr-member static System.DateTimeOffset.operator ==(System.DateTimeOffset, System.DateTimeOffset)*/
export function _553dcbd8f7ea1a16(left, right) {
  return GetUtcTicks(left) === GetUtcTicks(right);
}
/*jazor:clr-member static System.DateTimeOffset.operator !=(System.DateTimeOffset, System.DateTimeOffset)*/
export function _9f6eec56175d9528(left, right) {
  return GetUtcTicks(left) !== GetUtcTicks(right);
}
/*jazor:clr-member static System.DateTimeOffset.operator <(System.DateTimeOffset, System.DateTimeOffset)*/
export function _43aa45c9517f4d47(left, right) {
  return GetUtcTicks(left) < GetUtcTicks(right);
}
/*jazor:clr-member static System.DateTimeOffset.operator <=(System.DateTimeOffset, System.DateTimeOffset)*/
export function _a6755e7fc2ead5b5(left, right) {
  return GetUtcTicks(left) <= GetUtcTicks(right);
}
/*jazor:clr-member static System.DateTimeOffset.operator >(System.DateTimeOffset, System.DateTimeOffset)*/
export function _84d1b669e69cd9bf(left, right) {
  return GetUtcTicks(left) > GetUtcTicks(right);
}
/*jazor:clr-member static System.DateTimeOffset.operator >=(System.DateTimeOffset, System.DateTimeOffset)*/
export function _1cb1a326e417bc9b(left, right) {
  return GetUtcTicks(left) >= GetUtcTicks(right);
}
/*jazor:clr-member System.DateTimeOffset.Deconstruct(out System.DateOnly, out System.TimeOnly, out System.TimeSpan)*/
export function _6ec7dc3f674ff16c(instance, date, time, offset) {
  return [new JDateOnly(_127105b7a40a7665(instance), _79eb4c93cea58d59(instance), _ba8df912681fe784(instance)), new JTimeOnly(_90401f92f6a9141e(instance).ticks), new JTimeSpan(instance.offsetTicks)];
}
/*jazor:clr-member static System.DateTimeOffset.TryParse(string, System.IFormatProvider, out System.DateTimeOffset)*/
export function _61ef673e0dd00ab0(s, provider, result) {
  return _2fd90dc37b274014(s, result);
}
/*jazor:clr-member static System.DateTimeOffset.Parse(System.ReadOnlySpan<char>, System.IFormatProvider)*/
export function _b0967252268296ed(s, provider) {
  return ParseCore(s);
}
/*jazor:clr-member static System.DateTimeOffset.TryParse(System.ReadOnlySpan<char>, System.IFormatProvider, out System.DateTimeOffset)*/
export function _c9e042e683205a8b(s, provider, result) {
  return _2fd90dc37b274014(s, result);
}
/*jazor:clr-member static System.DateTimeOffset.Now.get*/
export function _e679a7abf50cf648() {
  let now = new Date;
  let offsetTicks = BigInt(-now.getTimezoneOffset() | 0) * get_OffsetMinuteTicks();
  return CreateDateTimeOffset_f2ff91c46d03d8b1(new Date(now.getTime()), offsetTicks);
}
