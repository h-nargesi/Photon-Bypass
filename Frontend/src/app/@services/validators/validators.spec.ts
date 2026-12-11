import { AbstractControl, FormControl, FormGroup, Validators } from '@angular/forms';
import { MobileValidators } from './mobile-validators';
import { PasswordValidators } from './password-validators';

describe('PasswordValidators', () => {
  describe('ValidationPattern', () => {
    const pattern = new RegExp(`^(?:${PasswordValidators.ValidationPattern})$`);

    it('accepts latin passwords with digits and both cases', () => {
      expect(pattern.test('Abc1234')).toBeTrue();
      expect(pattern.test('Passw0rd')).toBeTrue();
    });

    it('rejects latin passwords without upper case', () => {
      expect(pattern.test('abc1234')).toBeFalse();
    });

    it('rejects latin passwords without lower case', () => {
      expect(pattern.test('ABC1234')).toBeFalse();
    });

    it('rejects passwords without any digit', () => {
      expect(pattern.test('Abcdefg')).toBeFalse();
    });

    it('accepts Persian letters with Persian digits', () => {
      expect(pattern.test('کاربر۱۲۳۴')).toBeTrue();
    });

    it('rejects Persian letters without digits', () => {
      expect(pattern.test('کاربرکاربر')).toBeFalse();
    });
  });

  describe('confirmPassword', () => {
    function group(password: string, confirm: string): FormGroup {
      return new FormGroup({
        password: new FormControl(password),
        confirmPassword: new FormControl(confirm),
      });
    }

    it('passes when the confirm value matches a valid password', () => {
      const control = group('Passw0rd', 'Passw0rd');

      expect(PasswordValidators.confirmPassword(control as AbstractControl)).toBeNull();
      expect(control.get('confirmPassword')?.errors).toBeNull();
    });

    it('fails and flags the confirm field on mismatch', () => {
      const control = group('Passw0rd', 'Typo1234');

      const errors = PasswordValidators.confirmPassword(control as AbstractControl);

      expect(errors).toEqual({ passwordMismatch: true });
      expect(control.get('confirmPassword')?.errors).toEqual({ passwordMismatch: true });
    });

    it('fails when the password control itself is invalid', () => {
      const control = group('Passw0rd', 'Passw0rd');
      control.get('password')?.setErrors({ minlength: true });

      const errors = PasswordValidators.confirmPassword(control as AbstractControl);

      expect(errors).toEqual({ passwordMismatch: true });
    });
  });
});

describe('MobileValidators (Docs/43)', () => {
  describe('Pattern — the backend mobile CHECK', () => {
    const pattern = new RegExp(`^(?:${MobileValidators.Pattern})$`);

    it('accepts the 0-prefixed and +98-prefixed shapes', () => {
      expect(pattern.test('09123456789')).toBeTrue();
      expect(pattern.test('+989123456789')).toBeTrue();
    });

    it('rejects short, long and junk values', () => {
      expect(pattern.test('12345')).toBeFalse();
      expect(pattern.test('0912345678')).toBeFalse();
      expect(pattern.test('+98912345678')).toBeFalse();
      expect(pattern.test('+98 912 345 6789')).toBeFalse();
    });

    it('rejects the raw Persian digits — JS \\d is ASCII only', () => {
      expect(pattern.test('۰۹۱۲۳۴۵۶۷۸۹')).toBeFalse();
    });
  });

  describe('normalize', () => {
    it('maps Persian digits to ASCII', () => {
      expect(MobileValidators.normalize('۰۹۱۲۳۴۵۶۷۸۹')).toBe('09123456789');
    });

    it('maps Arabic-Indic digits to ASCII', () => {
      expect(MobileValidators.normalize('٠٩١٢٣٤٥٦٧٨٩')).toBe('09123456789');
    });

    it('drops the separators of a pasted number', () => {
      expect(MobileValidators.normalize('+98 912-345 (6789)')).toBe('+989123456789');
    });

    it('is idempotent and leaves a junk shape untouched', () => {
      const once = MobileValidators.normalize('+98 912 345 6789');

      expect(MobileValidators.normalize(once)).toBe(once);
      expect(MobileValidators.normalize('12345')).toBe('12345');
    });
  });

  describe('normalizeControl', () => {
    it('writes the normalized value back and revalidates', () => {
      const control = new FormControl('۰۹۱۲۳۴۵۶۷۸۹', Validators.pattern(MobileValidators.Pattern));

      expect(control.invalid).toBeTrue();

      MobileValidators.normalizeControl(control);

      expect(control.value).toBe('09123456789');
      expect(control.valid).toBeTrue();
    });

    it('never touches an empty or already-normalized value', () => {
      const empty = new FormControl('');
      const clean = new FormControl('+989123456789');

      MobileValidators.normalizeControl(empty);
      MobileValidators.normalizeControl(clean);

      expect(empty.value).toBe('');
      expect(clean.value).toBe('+989123456789');
      expect(clean.pristine).toBeTrue();
    });
  });

  describe('emailOrMobile — the backend pair rule', () => {
    function group(email: string, mobile: string): FormGroup {
      return new FormGroup({
        email: new FormControl(email, Validators.email),
        mobile: new FormControl(mobile, Validators.pattern(MobileValidators.Pattern)),
      });
    }

    it('flags the email control when both fields are empty', () => {
      const control = group('', '');

      const errors = MobileValidators.emailOrMobile(control as AbstractControl);

      expect(errors).toEqual({ emailOrMobile: true });
      expect(control.get('email')?.hasError('emailOrMobile')).toBeTrue();
    });

    it('clears its own error when either field is filled', () => {
      const control = group('', '');

      MobileValidators.emailOrMobile(control as AbstractControl);
      control.get('mobile')?.setValue('09123456789');
      MobileValidators.emailOrMobile(control as AbstractControl);

      expect(control.get('email')?.errors).toBeNull();
      expect(control.get('email')?.valid).toBeTrue();
    });

    it('keeps the other errors of the email control intact', () => {
      const control = group('not-an-email', '');

      MobileValidators.emailOrMobile(control as AbstractControl);
      control.get('mobile')?.setValue('09123456789');
      MobileValidators.emailOrMobile(control as AbstractControl);

      expect(control.get('email')?.hasError('email')).toBeTrue();
      expect(control.get('email')?.hasError('emailOrMobile')).toBeFalse();
    });

    it('passes when only the email is set', () => {
      const control = group('a@t.l', '');

      expect(MobileValidators.emailOrMobile(control as AbstractControl)).toBeNull();
      expect(control.get('email')?.errors).toBeNull();
    });
  });
});
