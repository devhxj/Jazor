namespace Jazor.CLR;

[ECMAScriptModule("./clr/System/EnumText.js")]
internal static class EnumText
{
    internal static string FormatNames(BigInt value, Number width, Array<BigInt> masks, Array<string> names, bool flags)
    {
        var remaining = BigInt.AsUintN(width, value);
        if (!flags || remaining == BigInt.Zero)
        {
            var exact = masks.IndexOf(remaining);
            return exact >= 0 ? names[exact] : value.ToString();
        }

        // Consume the largest named bit patterns first, but display names in ascending order.
        // If any bits remain, the CLR prints the entire original signed or unsigned value.
        var parts = new Array<string>();
        for (var index = masks.Length - 1; index >= 0; index--)
        {
            var mask = masks[index];
            if (mask == BigInt.Zero || (remaining & mask) != mask)
                continue;

            parts.Push(names[index]);
            remaining ^= mask;
            if (remaining == BigInt.Zero)
                return parts.Reverse().Join(", ");
        }

        return value.ToString();
    }
}
