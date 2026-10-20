import { normalizeRegistrationPhone } from './registration-phone';

// Same cases as tests/TeacherOS.UnitTests/RegistrationPhoneNumberTests.cs: the form must
// accept exactly what the server accepts.
describe('normalizeRegistrationPhone', () => {
  it.each([
    ['01012345678', '201012345678'],
    ['+20 101 234 5678', '201012345678'],
    ['00201012345678', '201012345678'],
    ['٠١٠١٢٣٤٥٦٧٨', '201012345678'],
    ['۰۱۰۱۲۳۴۵۶۷۸', '201012345678'],
    ['01512345678', '201512345678'],
    ['+44 7700 900123', '447700900123'],
    ['+966 50 123 4567', '966501234567'],
    ['00966501234567', '966501234567'],
    ['+٩٦٦٥٠١٢٣٤٥٦٧', '966501234567'],
    ['+1 (202) 555-0123', '12025550123'],
    ['+65 8123 4567', '6581234567'],
    ['1012345678', '201012345678'],
    ['201012345678', '201012345678'],
    ['+20 0101 234 5678', '201012345678'],
    ['+966 050 123 4567', '966501234567'],
    ['‎+966 50 123 4567', '966501234567'],
    ['⁦010 1234 5678⁩', '201012345678'],
    ['010 1234 5678', '201012345678'],
    ['010.1234.5678', '201012345678'],
  ])('accepts %s', (phone, expected) => {
    expect(normalizeRegistrationPhone(phone)).toBe(expected);
  });

  it.each([
    '', '1234', '+0201012345678', '01012345678abc', '+2010123456789999', '0101+2345678',
    '12345678', '020 101 234 5678', '0223456789', '01312345678', '0101234567',
    '+966 40 123 4567', '966501234567',
  ])('rejects %s', (phone) => {
    expect(normalizeRegistrationPhone(phone)).toBeNull();
  });

  it('reads local numbers with the configured country code', () => {
    expect(normalizeRegistrationPhone('0501234567', '966')).toBe('966501234567');
  });
});
