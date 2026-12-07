/// Public, unauthenticated frontend configuration (backend `AppConfigModel`, Docs/20 D11).
export interface AppConfig {
  allowRegistration: boolean;
  /// Docs/42: the new-account sales freeze — the renewal form's new-account
  /// mode needs it in addition to the user's own capability.
  allowNewAccount: boolean;
  supportContactInfo?: string | null;
  supportDescription?: string | null;
}
