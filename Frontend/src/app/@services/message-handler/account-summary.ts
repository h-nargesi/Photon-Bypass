import { UserAccountRow } from '../../@models';
import { TranslationService } from '../translation/translation-service';
import { printTraffic } from './capacity-printer';

/// One line of an account's plan summary (IDEAS 5): `compact` lines feed the
/// list-row tooltip, every line the user card.
export interface SummaryEntry {
  key: string;
  /// Empty for the single "no plan" line — it reads as one sentence.
  label: string;
  value: string;
  compact: boolean;
}

type Translate = (path: string, params?: string[]) => string;

const PLAN_TEXT = 'management.users.plan.';

/// Pure summary of one VPN account (IDEAS 5): "no plan" until the first
/// purchase, then the latest plan in a fixed order. A null limit/expiry on a
/// settled renewal is unlimited (IDEAS 1 semantics), unlike a plan record.
/// Traffic goes through `printTraffic` only (Docs/24 D8) — never raw bytes.
export function accountSummary(
  account: UserAccountRow,
  translate: Translate = TranslationService.translate,
): SummaryEntry[] {
  const entry = (key: string, value: string, compact = false): SummaryEntry => ({
    key,
    label: translate(`${PLAN_TEXT}${key}`),
    value,
    compact,
  });

  if (!account.hasPlan) {
    return [{ key: 'none', label: '', value: translate(`${PLAN_TEXT}none`), compact: true }];
  }

  const unlimited = translate(`${PLAN_TEXT}unlimited`);
  const counted = (key: string, value: number) => translate(`${PLAN_TEXT}${key}`, [String(value)]);
  const date = (value?: number | null) =>
    value === undefined || value === null ? '' : new Date(value).toLocaleDateString('fa-IR');

  const entries: SummaryEntry[] = [
    entry('expiry', account.expirationDate ? date(account.expirationDate) : unlimited, true),
    entry('days', account.timeLimitInDays == null ? unlimited : counted('days-value', account.timeLimitInDays)),
    entry('traffic-left', account.trafficLeft == null ? unlimited : printTraffic(account.trafficLeft), true),
    entry('traffic-limit', account.trafficLimit == null ? unlimited : printTraffic(account.trafficLimit)),
    entry('traffic-used', printTraffic(account.trafficUsed ?? 0)),
    entry('simultaneous-users', counted('users', account.simultaneousUser ?? 0), true),
  ];

  // Docs/39 D8: a pending first-auth plan leads with its lifecycle line — the
  // expiry row below it is the activation deadline, not a spent window
  if (account.activationPending) {
    entries.unshift({ key: 'first-auth', label: '', value: translate(`${PLAN_TEXT}first-auth`), compact: true });
  }

  if (account.rateLimitInMeg != null) {
    entries.push(entry('rate-limit', counted('bandwidth', account.rateLimitInMeg), true));
  }

  entries.push(
    entry(
      'last-connect',
      account.lastConnectTime ? date(account.lastConnectTime) : translate(`${PLAN_TEXT}never-connected`),
    ),
    entry('created', date(account.created)),
  );

  return entries;
}
