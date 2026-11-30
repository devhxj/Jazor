export function FormatNames(value, width, masks, names, flags) {
  let remaining = BigInt.asUintN(width, value);
  if (!flags || remaining === 0n) {
    let exact = masks.indexOf(remaining);
    return exact >= 0 ? names[exact] : value.toString();
  }
  let parts = new Array;
  for (let index = masks.length - 1; index >= 0; index--) {
    let mask = masks[index];
    if (mask === 0n || (remaining & mask) !== mask)
      continue;
    parts.push(names[index]);
    remaining ^= mask;
    if (remaining === 0n)
      return parts.reverse().join(", ");
  }
  return value.toString();
}
