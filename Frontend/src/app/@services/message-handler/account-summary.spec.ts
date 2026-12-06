import { UserAccountRow, VpnAccountStatus } from '../../@models';
import { BYTES_PER_GIGABYTE } from './capacity-printer';
import { accountSummary } from './account-summary';

describe('accountSummary (IDEAS 5)', () => {
  const keys = (entries: { key: string }[]) => entries.map((entry) => entry.key);

  // records the translation path so the stub needs no texts
  const translate = (path: string, params?: string[]) =>
    params ? `${path}[${params.join(',')}]` : path;

  const base: UserAccountRow = {
    id: 1,
    username: 'sub1',
    realmId: 1,
    status: VpnAccountStatus.Active,
    created: 1700000000000,
  };

  it('prints a single "no plan" line until the first purchase', () => {
    const entries = accountSummary({ ...base }, translate);

    expect(keys(entries)).toEqual(['none']);
    expect(entries[0].value).toBe('management.users.plan.none');
    expect(entries[0].label).toBe('');
    expect(entries[0].compact).toBeTrue();
  });

  it('lists the plan in a fixed order and marks the tooltip set', () => {
    const entries = accountSummary(
      {
        ...base,
        hasPlan: true,
        simultaneousUser: 2,
        expirationDate: 1893456000000,
        timeLimitInDays: 120,
        trafficLimit: 25 * BYTES_PER_GIGABYTE,
        trafficUsed: 5 * BYTES_PER_GIGABYTE,
        trafficLeft: 20 * BYTES_PER_GIGABYTE,
        rateLimitInMeg: 10,
        lastConnectTime: 1700000000000,
      },
      translate,
    );

    expect(keys(entries)).toEqual([
      'expiry',
      'days',
      'traffic-left',
      'traffic-limit',
      'traffic-used',
      'simultaneous-users',
      'rate-limit',
      'last-connect',
      'created',
    ]);

    // the compact set is what the list-row tooltip prints
    expect(keys(entries.filter((entry) => entry.compact))).toEqual([
      'expiry',
      'traffic-left',
      'simultaneous-users',
      'rate-limit',
    ]);

    expect(entries.find((entry) => entry.key === 'days')!.value).toBe(
      'management.users.plan.days-value[120]',
    );
    expect(entries.find((entry) => entry.key === 'simultaneous-users')!.value).toBe(
      'management.users.plan.users[2]',
    );
    expect(entries.find((entry) => entry.key === 'rate-limit')!.value).toBe(
      'management.users.plan.bandwidth[10]',
    );
  });

  it('a null limit/expiry on a settled renewal is unlimited, not "no plan"', () => {
    const entries = accountSummary(
      { ...base, hasPlan: true, simultaneousUser: 1 },
      translate,
    );

    expect(entries.map((entry) => entry.key)).not.toContain('none');
    expect(entries.find((entry) => entry.key === 'expiry')!.value).toBe('management.users.plan.unlimited');
    expect(entries.find((entry) => entry.key === 'days')!.value).toBe('management.users.plan.unlimited');
    expect(entries.find((entry) => entry.key === 'traffic-left')!.value).toBe('management.users.plan.unlimited');
    expect(entries.find((entry) => entry.key === 'traffic-limit')!.value).toBe('management.users.plan.unlimited');
  });

  it('a pending first-auth plan leads with its lifecycle line (Docs/39 D8)', () => {
    const entries = accountSummary(
      {
        ...base,
        hasPlan: true,
        simultaneousUser: 1,
        timeLimitInDays: 30,
        activationPending: true,
        // the stored date is the activation deadline while pending (Docs/39 D1)
        expirationDate: 1893456000000,
      },
      translate,
    );

    expect(entries[0]).toEqual({
      key: 'first-auth',
      label: '',
      value: 'management.users.plan.first-auth',
      compact: true,
    });
    // the expiry row still prints the deadline date
    expect(entries.find((entry) => entry.key === 'expiry')!.key).toBe('expiry');
  });

  it('omits the rate limit when unset and names a never-connected account', () => {
    const entries = accountSummary(
      { ...base, hasPlan: true, simultaneousUser: 1, rateLimitInMeg: null },
      translate,
    );

    expect(keys(entries)).not.toContain('rate-limit');
    expect(entries.find((entry) => entry.key === 'last-connect')!.value).toBe(
      'management.users.plan.never-connected',
    );
    expect(entries.find((entry) => entry.key === 'traffic-used')!.value).toBe('۰ B');
  });

  it('formats traffic through printTraffic — never raw bytes (Docs/24 D8)', () => {
    const fa = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 1 });
    const entries = accountSummary(
      {
        ...base,
        hasPlan: true,
        simultaneousUser: 1,
        trafficLimit: 25 * BYTES_PER_GIGABYTE,
        trafficUsed: 300 * 1024 ** 2,
        trafficLeft: 512,
      },
      translate,
    );

    expect(entries.find((entry) => entry.key === 'traffic-limit')!.value).toBe(`${fa.format(25)} GB`);
    expect(entries.find((entry) => entry.key === 'traffic-used')!.value).toBe(`${fa.format(300)} MB`);
    expect(entries.find((entry) => entry.key === 'traffic-left')!.value).toBe(`${fa.format(512)} B`);
  });

  it('reads the real Persian texts by default', () => {
    const [entry] = accountSummary({ ...base });

    expect(entry.value).toBe('بدون پلن');
  });
});
