import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';

/**
 * Mobile-number validation shared by every profile form (create user, user
 * card, register — Docs/43). The pattern is the backend rule
 * (`AccountBusiness.MobileNumberPattern`): `+` + country code + 10 digits,
 * or a leading `0` + 10 digits. Persian (U+06F0..06F9) and Arabic-Indic
 * (U+0660..0669) digits are normalized to ASCII before validation — a
 * Persian keyboard must never be a silent refusal (the JS `\d` only matches
 * ASCII, so the raw value would fail every pattern invisibly).
 */
export class MobileValidators {
  /// `^(+\d{2}|0)\d{10}$` — identical to the backend mobile CHECK.
  static Pattern: string = '^(\\+\\d{2}|0)\\d{10}$';

  /// Maps Persian/Arabic-Indic digits to ASCII and drops the separators a
  /// pasted phone number commonly carries. Idempotent: a normalized value
  /// passes through unchanged.
  static normalize(value: string): string {
    return value
      .replace(/[۰-۹]/g, (digit) => String(digit.charCodeAt(0) - 0x06f0))
      .replace(/[٠-٩]/g, (digit) => String(digit.charCodeAt(0) - 0x0660))
      .replace(/[\s\-()]/g, '');
  }

  /// Normalizes the control's value in place (validation re-runs on the
  /// write). Called on the field's blur and at the top of every submit —
  /// never during typing, so the caret is never fought.
  static normalizeControl(control: AbstractControl): void {
    const value = control.value;
    if (typeof value !== 'string' || !value.length) return;

    const normalized = MobileValidators.normalize(value);
    if (normalized !== value) control.setValue(normalized);
  }

  /// Group validator (the `PasswordValidators.confirmPassword` pattern):
  /// mirrors the backend rule «ایمیل یا موبایل» — when both fields are
  /// empty the email control carries the error so the feedback renders
  /// under it; the error clears as soon as either field is filled. Only
  /// its own key is managed, never the other errors of the control.
  static emailOrMobile: ValidatorFn = (group: AbstractControl): ValidationErrors | null => {
    const email = group.get('email');
    const mobile = group.get('mobile');
    if (!email || !mobile) return null;

    const empty = (control: AbstractControl): boolean =>
      !control.value?.toString().trim().length;

    if (!empty(email) || !empty(mobile)) {
      if (email.errors?.['emailOrMobile']) {
        const { emailOrMobile, ...rest } = email.errors;
        email.setErrors(Object.keys(rest).length ? rest : null);
      }
      return null;
    }

    email.setErrors({ ...(email.errors ?? {}), emailOrMobile: true });
    return { emailOrMobile: true };
  };
}
