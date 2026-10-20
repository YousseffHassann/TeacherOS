/** Mobile national-number shapes, mirroring `RegistrationPhoneNumber.MobileNumbers` on the server. */
const MOBILE_NUMBERS: Record<string, RegExp> = {
  '20': /^1[0125][0-9]{8}$/, // Egypt: 010 / 011 / 012 / 015 + 8 digits
  '966': /^5[0-9]{8}$/, // Saudi Arabia: 05x xxx xxxx
};

/** Mirrors server signup validation (`RegistrationPhoneNumber.TryNormalize`): international
 *  digits for a reachable WhatsApp mobile, or null. Accepts Arabic and Persian keyboard digits
 *  and drops the invisible bidi marks RTL text wraps around copied numbers. */
export function normalizeRegistrationPhone(value: string, countryCode = '20'): string | null {
  const cleaned = value
    .replace(/\p{Cf}/gu, '')
    .replace(/[٠-٩۰-۹]/g, (digit) => String(digit.charCodeAt(0) - (digit <= '٩' ? 0x0660 : 0x06f0)))
    .trim();
  if (!/^\+?[0-9\s().-]+$/.test(cleaned)) return null;

  let digits = cleaned.replace(/\D/g, '');
  if (!cleaned.startsWith('+')) {
    if (digits.startsWith('00')) digits = digits.slice(2);
    else if (digits.startsWith('0')) digits = countryCode + digits.slice(1);
    else if (!digits.startsWith(countryCode)) digits = countryCode + digits; // lost its 0
  }

  const known = [...Object.keys(MOBILE_NUMBERS), countryCode].find((code) => digits.startsWith(code));
  if (known && digits[known.length] === '0') digits = known + digits.slice(known.length + 1); // +20 0101…

  if (!/^[1-9][0-9]{9,14}$/.test(digits)) return null;
  const mobile = known ? MOBILE_NUMBERS[known] : undefined;
  return mobile && !mobile.test(digits.slice(known!.length)) ? null : digits;
}

export function isRegistrationPhone(value: string, countryCode = '20'): boolean {
  return normalizeRegistrationPhone(value, countryCode) !== null;
}
