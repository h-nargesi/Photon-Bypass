import { CommonModule } from '@angular/common';
import { Component, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Subject, catchError, EMPTY, switchMap } from 'rxjs';
import {
  BorderDirective,
  ButtonDirective,
  ButtonGroupComponent,
  CalloutComponent,
  FormControlDirective,
  CardBodyComponent,
  CardComponent,
  CardFooterComponent,
  CardHeaderComponent,
  ColComponent,
  FormCheckLabelDirective,
  InputGroupComponent,
  InputGroupTextDirective,
  PlaceholderAnimationDirective,
  PlaceholderDirective,
  RowComponent,
} from '@coreui/angular';
import {
  NewAccountRequest,
  RenewalRequest,
  PriceModel,
  RealmChoice,
  RenewalResult,
  UserModel,
  VpnAccountStatus,
  PlanChoice,
  PlanInfo,
  EstimateResult,
} from '../@models';
import {
  bytesToGigabytes,
  printMoney,
  printTraffic,
  TranslationPipe,
  TranslationService,
  UserService,
} from '../@services';
import { AppConfigService } from '../@services/api-services/app-config-service';
import { ChoiceCard, ChoiceCardsComponent } from '../@components/choice-cards/choice-cards.component';
import { AxisButtonsComponent } from '../@components/axis-buttons/axis-buttons.component';
import { RenewalService } from './renewal.service';

/// An axis is constrained only when its base and ceiling are both set
/// (Docs/29) — an open axis belongs to the plan's calculator.
function constrained(base?: number | null, ceiling?: number | null): boolean {
  return base != null && base > 0 && ceiling != null;
}

/// The menu of a constrained axis: multiples of its base up to the ceiling,
/// capped for the request axis type (Docs/34 D9).
function axisOptions(base?: number | null, ceiling?: number | null, cap: number = Number.MAX_SAFE_INTEGER): number[] {
  if (!constrained(base, ceiling) || !Number.isInteger(base) || !Number.isInteger(ceiling)) {
    return [];
  }

  const options: number[] = [];

  for (let value = base!; value <= Math.min(ceiling!, cap); value += base!) {
    options.push(value);
  }

  return options;
}

/// The same multiples, as the min/max/step of a range input. The steps stay
/// the plan's base, so the slider can only land on a value the request accepts.
type AxisRange = { min: number; max: number; step: number };

function axisRange(options: number[]): AxisRange | undefined {
  if (options.length < 1) return undefined;

  return {
    min: options[0],
    max: options[options.length - 1],
    step: options.length > 1 ? options[1] - options[0] : 1,
  };
}

@Component({
  selector: 'app-renewal',
  imports: [
    CommonModule,
    FormsModule,
    RowComponent,
    ColComponent,
    CardComponent,
    CardHeaderComponent,
    CardBodyComponent,
    CardFooterComponent,
    ButtonDirective,
    ButtonGroupComponent,
    CalloutComponent,
    FormCheckLabelDirective,
    BorderDirective,
    FormControlDirective,
    InputGroupComponent,
    InputGroupTextDirective,
    PlaceholderDirective,
    PlaceholderAnimationDirective,
    TranslationPipe,
    ChoiceCardsComponent,
    AxisButtonsComponent,
  ],
  templateUrl: './renewal.component.html',
  styleUrl: './renewal.component.scss',
  providers: [RenewalService],
})
export class RenewalComponent implements OnInit {
  /// The traffic request axis is a whole-GB number (Docs/24 D8): options cap
  /// at the wire type's limit so a huge ceiling cannot break the request.
  private readonly trafficOptionCap = 32767;

  readonly timeUnit!: string;
  readonly trafficUnit!: string;

  color: string = 'secondary';
  selectedTime = 0;
  selectedTraffic = 0;
  selectedUserCount = 0;
  selectedBandwidth = 0;
  cost: string = '--';

  renewal = {} as RenewalRequest;
  current_user!: UserModel;
  prices?: PriceModel[];
  result?: RenewalResult;
  submitting = false;

  /// Docs/22 §3.3: renewal of the selected account, a brand-new account
  /// (realm + username, acting user only), or nothing to purchase because
  /// the selected panel user has no VPN account.
  mode: 'renew' | 'new-account' | 'unavailable' = 'renew';
  realms: RealmChoice[] = [];
  newAccount = {} as NewAccountRequest;
  requiresRealmChoice = false;
  selectedRealmId?: number;

  /// Docs/34 D8: the card picker state — realms first when a choice is
  /// needed, then the plans of that realm.
  plans: PlanChoice[] = [];
  plansLoaded = false;
  selectedPlan?: PlanChoice;

  /// The open axes display the calculator's answer (Docs/34 D9).
  estimate?: EstimateResult;

  /// Docs/42 D10: the app-level new-account freeze, mirrored from the
  /// public app-config. False until the config answers — the mode decision
  /// stays closed for a beat, never wrong.
  allow_new_account = false;

  /// The account's last plan values (plan-info) — the axis defaults.
  private last_plan?: Pick<PlanInfo, 'days' | 'gigabytes' | 'simultaneousUserCount' | 'bandwidth'>;

  private readonly estimate$ = new Subject<RenewalRequest>();

  constructor(
    private readonly service: RenewalService,
    private readonly user_service: UserService,
    private readonly app_config: AppConfigService,
    private readonly router: Router,
    private readonly translation: TranslationService
  ) {
    this.timeUnit = translation.translate('renewal.labels.monthly.unit');
    this.trafficUnit = translation.translate('renewal.labels.traffic.unit');
  }

  get hasSubUsers(): boolean {
    return this.user_service.hasSubUsers;
  }

  get hasAccounts(): boolean {
    return this.user_service.accounts.length > 0;
  }

  get currentAccountUsername(): string {
    return this.user_service.currentAccount?.username ?? '';
  }

  /// Docs/31 D3: the selected account is Deactivated (abandoned) — its
  /// renewal revives it, so the form says so instead of looking broken
  get renewalRevivesAccount(): boolean {
    return this.user_service.currentAccount?.status === VpnAccountStatus.Deactivated;
  }

  get targetName(): string | undefined {
    return this.user_service.targetName;
  }

  /// The foreign panel user the purchase is issued for (Docs/44): the
  /// admin/manager-selected target, or nothing when the acting user buys
  /// for itself.
  get onBehalfTarget(): string | undefined {
    const target = this.user_service.targetName;
    return target && target !== this.current_user?.username ? target : undefined;
  }

  /// First purchase needs the capability on the acting user (Docs/40 D5:
  /// the server refuses a Customer's NewAccount with 403) plus the two
  /// independent sources of Docs/42 D10: the user's derived flags (ladder +
  /// prefix, single source: the model) and the app-level freeze from the
  /// public app-config — the admin keeps the tool while frozen, exactly
  /// like the server's exemption (Docs/42 D9). Docs/44 opens the same form
  /// for a foreign target: the actor gate is the derived isManager flag (an
  /// admin included — a manager serves its dependents, Docs/40 D5) and the
  /// target must carry a prefix — the base of the username it issues.
  get canStartNewAccount(): boolean {
    const self = this.onBehalfTarget === undefined;
    const actor_may_create = self
      ? this.user_service.canCreateAccount
      : this.user_service.isManager;
    const freeze_allows = this.allow_new_account || this.user_service.isAdmin;

    return actor_may_create && freeze_allows && (self || !!this.accountPrefix);
  }

  /// Docs/44: a capable actor faces a prefix-less target — the actionable
  /// hint replaces the closed form (the prefix is the only blocker left).
  get targetPrefixMissing(): boolean {
    return (
      this.mode === 'unavailable' &&
      this.onBehalfTarget !== undefined &&
      this.user_service.isManager &&
      (this.allow_new_account || this.user_service.isAdmin) &&
      !this.accountPrefix
    );
  }

  /// Docs/42 + Docs/44: the namespace root of the username the form issues —
  /// the acting user's own, or the on-behalf target's. It is the prepend of
  /// the username field and the gate of the on-behalf form.
  get accountPrefix(): string | undefined {
    return (this.onBehalfTarget === undefined
      ? this.current_user?.accountPrefix
      : this.user_service.targetUser?.accountPrefix) ?? undefined;
  }

  /// Docs/42 D8: the wire keeps full usernames — the field shows the suffix
  /// only and composes prefix + suffix back on every edit. The suggestion
  /// arrives as a full name and is stripped for display here.
  get newAccountSuffix(): string {
    const username = this.newAccount.username ?? '';
    const prefix = this.accountPrefix;
    return prefix && username.startsWith(prefix) ? username.slice(prefix.length) : username;
  }

  set newAccountSuffix(suffix: string) {
    this.newAccount.username = (this.accountPrefix ?? '') + suffix;
  }

  get daysConstrained(): boolean {
    return constrained(this.selectedPlan?.daysBase, this.selectedPlan?.daysCeiling);
  }

  get trafficConstrained(): boolean {
    return constrained(this.selectedPlan?.trafficBaseBytes, this.selectedPlan?.trafficCeilingBytes);
  }

  get usersConstrained(): boolean {
    return constrained(this.selectedPlan?.connectionsBase, this.selectedPlan?.connectionsCeiling);
  }

  /// Docs/36: the bandwidth axis is the fourth purchase axis — Mbps
  /// integers, no unit conversion and no request-type cap (1..255 by the
  /// calculator contract).
  get bandwidthConstrained(): boolean {
    return constrained(this.selectedPlan?.bandwidthBase, this.selectedPlan?.bandwidthCeiling);
  }

  get daysOptions(): number[] {
    return axisOptions(this.selectedPlan?.daysBase, this.selectedPlan?.daysCeiling);
  }

  get trafficOptions(): number[] {
    return axisOptions(
      bytesToGigabytes(this.selectedPlan?.trafficBaseBytes ?? 0),
      bytesToGigabytes(this.selectedPlan?.trafficCeilingBytes ?? 0),
      this.trafficOptionCap,
    );
  }

  /// Traffic and duration use the template's range input; the other axes stay
  /// button rows because their option lists are short.
  get trafficRange(): AxisRange | undefined {
    return axisRange(this.trafficOptions);
  }

  get daysRange(): AxisRange | undefined {
    return axisRange(this.daysOptions);
  }

  get usersOptions(): number[] {
    return axisOptions(this.selectedPlan?.connectionsBase, this.selectedPlan?.connectionsCeiling);
  }

  get bandwidthOptions(): number[] {
    return axisOptions(this.selectedPlan?.bandwidthBase, this.selectedPlan?.bandwidthCeiling);
  }

  /// The disabled menu of an open axis shows the calculator's value once the
  /// estimate answered, the hint before it (Docs/34 D9).
  get timeDisplay(): string {
    const days = this.estimate?.days;
    return days != null ? `${days} ${this.timeUnit}` : this.translation.translate('renewal.labels.monthly.open');
  }

  get trafficDisplay(): string {
    const gigabytes = this.estimate?.gigabytes;
    return gigabytes != null ? `${gigabytes} ${this.trafficUnit}` : this.translation.translate('renewal.labels.traffic.open');
  }

  get usersDisplay(): string {
    const users = this.estimate?.simultaneousUserCount;
    return users != null ? `${users}` : this.translation.translate('renewal.labels.simultaneousUsers.open');
  }

  /// Realm cards show only the customer-facing title (Docs/24 D6).
  get realmCards(): ChoiceCard[] {
    return this.realms.map((realm) => ({
      id: realm.id,
      title: realm.title,
      disabled: !realm.isSelectable,
    }));
  }

  get planCards(): ChoiceCard[] {
    return this.plans.map((plan) => ({
      id: plan.id,
      title: plan.title,
      subtitle: [
        ...(plan.description ? [plan.description] : []),
        // Docs/39: the lifecycle label rides the card before the axis ranges
        ...(plan.startsOnFirstAuth ? [this.translation.translate('renewal.labels.first-auth')] : []),
        ...this.planRangeLines(plan),
      ],
    }));
  }

  /// Docs/34 D9: a purchase needs its plan and a value on every axis the
  /// plan constrains.
  get canSubmitSelection(): boolean {
    return (
      !!this.selectedPlan &&
      (!this.daysConstrained || !!this.renewal.days) &&
      (!this.trafficConstrained || !!this.renewal.gigabytes) &&
      (!this.usersConstrained || !!this.renewal.simultaneousUserCount) &&
      (!this.bandwidthConstrained || !!this.renewal.bandwidth)
    );
  }

  async ngOnInit() {
    // Docs/42 D10: the app-level freeze flag rides the public app-config
    // and races the user load. An answer before the user is loaded only
    // sets the flag (the upcoming mode decision reads it); a late answer
    // re-runs the decision — 'unavailable' may open into the first-purchase
    // form and vice versa. The renew mode never moves: its account exists
    // and the flag only gates new-account issuance.
    this.app_config.config().subscribe((config) => {
      const allowed = config?.allowNewAccount === true;

      if (allowed === this.allow_new_account) return;

      this.allow_new_account = allowed;

      if (this.current_user && this.mode !== 'renew') {
        this.decidePurchaseMode();
      }
    });

    // the account list arrives with the user load — decide the mode after it
    this.current_user = await this.user_service.user();
    this.decidePurchaseMode();

    this.service.realms().subscribe((realms) => (this.realms = realms));
    this.loadPrices();
    this.user_service.onTargetChanged.subscribe(() => this.onTargetMoved());
    this.user_service.onAccountChanged.subscribe(() => {
      // Stay on the first-purchase form while the current view still owns
      // it — self or on-behalf (Docs/44)
      if (this.mode === 'new-account' && this.canStartNewAccount) return;
      this.decidePurchaseMode();
    });

    this.estimate$
      .pipe(
        switchMap((plan) =>
          this.service.estimate(plan).pipe(catchError(() => EMPTY)),
        ),
      )
      .subscribe((cost) => {
        this.estimate = cost;
        this.color = cost ? 'primary' : 'secondary';
        this.cost = cost ? printMoney(cost.price) : '--';
      });
  }

  switchMode(mode: 'renew' | 'new-account') {
    if (mode === 'new-account' && !this.canStartNewAccount) {
      return;
    }

    this.mode = mode;

    if (mode === 'new-account') {
      this.loadNewAccountDefaults();
    } else {
      this.loadLastPlan();
    }
  }

  /// While another user's accounts are still loading, the list is empty.
  /// That must not open the acting user's first-purchase form.
  private onTargetMoved(): void {
    if (this.user_service.viewingOtherUser && !this.hasAccounts) {
      this.mode = 'unavailable';
      this.requiresRealmChoice = false;
      return;
    }

    this.decidePurchaseMode();
  }

  private decidePurchaseMode(): void {
    if (this.hasAccounts) {
      this.mode = 'renew';
      this.loadLastPlan();
      return;
    }

    if (this.canStartNewAccount) {
      this.mode = 'new-account';
      this.loadNewAccountDefaults();
      return;
    }

    this.mode = 'unavailable';
    this.requiresRealmChoice = false;
  }

  private loadNewAccountDefaults() {
    this.resetPlanChoice();
    this.selectedRealmId = undefined;

    // Docs/44: an on-behalf purchase names its target and takes the
    // target's namespace; the self flow keeps the request target-free
    // (`withoutUndefined` keeps the wire honest)
    this.newAccount = { target: this.onBehalfTarget };

    this.service.suggestUsername(this.onBehalfTarget).subscribe((username) => {
      this.newAccount.username = username;
    });
  }

  selectRealm(realmId: number) {
    if (this.selectedRealmId === realmId) return;

    this.selectedRealmId = realmId;

    if (this.mode === 'new-account') {
      this.newAccount.realmId = realmId;
      this.loadPlans(undefined, realmId, this.onBehalfTarget);
    } else {
      // the stale re-pick travels with the renewal request (Docs/22 D6)
      this.renewal.realmId = realmId;
      this.loadPlans(this.user_service.accountId, realmId);
    }
  }

  selectPlan(planId: number) {
    if (this.selectedPlan?.id === planId) return;

    this.selectedPlan = this.plans.find((plan) => plan.id === planId);
    this.estimate = undefined;

    // Docs/34 D9: the account's current value seeds a constrained axis when
    // the plan still offers it, the base otherwise. An open axis takes no
    // value — the calculator decides it.
    this.selectedTime = this.axisDefault(this.daysOptions, this.last_plan?.days);
    this.selectedTraffic = this.axisDefault(this.trafficOptions, this.last_plan?.gigabytes);
    this.selectedUserCount = this.axisDefault(this.usersOptions, this.last_plan?.simultaneousUserCount);
    this.selectedBandwidth = this.axisDefault(this.bandwidthOptions, this.last_plan?.bandwidth);

    this.syncAxisValues();
    this.fetchEstimate();
  }

  /// The axis rows report their clicked option (Docs/36); the guards of the
  /// old selects stay — an open axis or a repeated pick changes nothing.
  setTime(value: number) {
    if (!this.daysConstrained || value === 0 || this.renewal.days === value) return;
    this.selectedTime = value;
    this.color = 'primary';
    this.renewal.days = value;
    this.fetchEstimate();
  }

  setTraffic(value: number) {
    if (!this.trafficConstrained || value === 0 || this.renewal.gigabytes === value) return;
    this.selectedTraffic = value;
    this.color = 'primary';
    this.renewal.gigabytes = value;
    this.fetchEstimate();
  }

  setUserCount(value: number) {
    if (!this.usersConstrained || value === 0 || this.renewal.simultaneousUserCount === value) return;
    this.selectedUserCount = value;
    this.renewal.simultaneousUserCount = value;
    this.fetchEstimate();
  }

  setBandwidth(value: number) {
    if (!this.bandwidthConstrained || value === 0 || this.renewal.bandwidth === value) return;
    this.selectedBandwidth = value;
    this.renewal.bandwidth = value;
    this.fetchEstimate();
  }

  submit() {
    if (this.submitting || this.mode === 'unavailable' || !this.canSubmitSelection) {
      return;
    }

    this.submitting = true;

    if (this.mode === 'new-account') {
      this.submitNewAccount();
      return;
    }

    this.renewal.accountId = this.user_service.accountId;
    this.renewal.planId = this.selectedPlan?.id;

    this.service.renewal(RenewalComponent.withoutUndefined(this.renewal)).subscribe({
      next: (result) => this.finishPurchase(result),
      error: () => (this.submitting = false),
    });
  }

  /// Docs/22 D9: the first purchase carries realm + VPN username + plan;
  /// settlement (payment modal) creates the account and its first renewal
  /// atomically.
  private submitNewAccount() {
    const request = RenewalComponent.withoutUndefined({
      ...this.newAccount,
      days: this.renewal.days,
      gigabytes: this.renewal.gigabytes,
      simultaneousUserCount: this.renewal.simultaneousUserCount,
      bandwidth: this.renewal.bandwidth,
      planId: this.selectedPlan?.id,
    });

    if (!request.realmId) {
      this.submitting = false;
      return;
    }

    this.service.newAccount(request).subscribe({
      next: (result) => this.finishPurchase(result),
      error: () => (this.submitting = false),
    });
  }

  /// Docs/29: the invoice is issued on the payer's wallet — the target user
  /// when an admin buys on their behalf, the acting user otherwise (a manager
  /// pays themself). The payment page opens in the payer's view, and only the
  /// acting user's own balance display is refreshed from the response.
  private async finishPurchase(result: RenewalResult) {
    this.result = result;

    // A failed issue never reaches the subscriber's `error` callback — the
    // HTTP layer converts every API error into a result object, so it arrives
    // here as `next(null)` (the toast already showed the message). The form
    // must re-arm instead of dereferencing the null result.
    if (!result) {
      this.submitting = false;
      return;
    }

    const current_user = await this.user_service.user();
    const self = !result.payer || result.payer === current_user.username;

    if (self) {
      current_user.balance = result.currentPrice;
    }
    this.user_service.reload();

    if (result.invoiceCode) {
      this.router.navigate(['payment'], {
        queryParams: self
          ? { invoice: result.invoiceCode }
          : { invoice: result.invoiceCode, target: result.payer },
      });
    }

    this.submitting = false;
  }

  private axisDefault(options: number[], current?: number | null): number {
    if (options.length < 1) return 0;
    return current != null && options.includes(current) ? current : options[0];
  }

  /// The request carries only the axes the plan constrains (Docs/34 D9).
  private syncAxisValues(): void {
    this.renewal.days = this.daysConstrained ? this.selectedTime : undefined;
    this.renewal.gigabytes = this.trafficConstrained ? this.selectedTraffic : undefined;
    this.renewal.simultaneousUserCount = this.usersConstrained ? this.selectedUserCount : undefined;
    this.renewal.bandwidth = this.bandwidthConstrained ? this.selectedBandwidth : undefined;
  }

  private fetchEstimate() {
    if (!this.canSubmitSelection) {
      this.cost = '--';
      this.color = 'secondary';
      return;
    }

    this.estimate$.next(this.estimateRequest());
  }

  /// The wire drops undefined keys (JSON.stringify); keeping them out of the
  /// request objects makes the payloads honest for callers too.
  private static withoutUndefined<T extends object>(value: T): T {
    return Object.fromEntries(
      Object.entries(value).filter(([, entry]) => entry !== undefined),
    ) as T;
  }

  /// The estimate payload: the account for a renewal (its realm unless a
  /// stale re-pick chose one), the realm alone for a first purchase — plus
  /// the chosen plan and its constrained axes (Docs/34 D3). Docs/44: an
  /// on-behalf first purchase names its target so the estimate prices
  /// exactly what the purchase would issue.
  private estimateRequest(): RenewalRequest {
    const axes = {
      planId: this.selectedPlan?.id,
      days: this.renewal.days,
      gigabytes: this.renewal.gigabytes,
      simultaneousUserCount: this.renewal.simultaneousUserCount,
      bandwidth: this.renewal.bandwidth,
    };

    return RenewalComponent.withoutUndefined(
      this.mode === 'new-account'
        ? { realmId: this.newAccount.realmId, target: this.newAccount.target, ...axes }
        : { accountId: this.user_service.accountId, realmId: this.renewal.realmId, ...axes },
    );
  }

  private async loadLastPlan() {
    this.current_user = await this.user_service.user();

    this.service.info(this.user_service.accountId).subscribe((plan) => {
      if (!plan) return;

      // PlanInfo carries display-only fields (requiresRealmChoice, realmId).
      // The renewal POST is a RenewalRequest: realmId stays absent until a
      // stale account re-picks a realm.
      this.renewal = { accountId: plan.accountId };
      this.requiresRealmChoice = plan.requiresRealmChoice;
      this.last_plan = {
        days: plan.days,
        gigabytes: plan.gigabytes,
        simultaneousUserCount: plan.simultaneousUserCount,
        bandwidth: plan.bandwidth,
      };

      if (this.requiresRealmChoice) {
        // Docs/34 D8: the realm cards come first — the plans of the chosen
        // realm load after the pick
        this.resetPlanChoice();
        this.selectedRealmId = undefined;
        return;
      }

      this.loadPlans(plan.accountId, plan.realmId);
    });
  }

  private loadPlans(accountId: number | undefined, realmId: number | undefined, target?: string): void {
    this.resetPlanChoice();
    this.plansLoaded = false;

    this.service.plans(accountId, realmId, target).subscribe((plans) => {
      this.plans = plans;
      this.plansLoaded = true;

      // a group with exactly one plan behaves like the old single-plan form:
      // it is preselected (the null-plan rule, Docs/29)
      if (plans.length === 1) {
        this.selectPlan(plans[0].id);
      }
    });
  }

  private resetPlanChoice(): void {
    this.plans = [];
    this.plansLoaded = false;
    this.selectedPlan = undefined;
    this.estimate = undefined;
    this.cost = '--';
    this.color = 'secondary';
    this.selectedTime = 0;
    this.selectedTraffic = 0;
    this.selectedUserCount = 0;
    this.selectedBandwidth = 0;
  }

  private loadPrices() {
    this.service.prices().subscribe((prices) => (this.prices = prices));
  }

  /// The axis ranges a plan card shows (Docs/34 D7); an open axis says so.
  private planRangeLines(plan: PlanChoice): string[] {
    const open = this.translation.translate('renewal.plan.range.open');

    const days = constrained(plan.daysBase, plan.daysCeiling)
      ? `${plan.daysBase} تا ${plan.daysCeiling}`
      : open;

    const traffic = constrained(plan.trafficBaseBytes, plan.trafficCeilingBytes)
      ? `${printTraffic(plan.trafficBaseBytes ?? undefined)} تا ${printTraffic(plan.trafficCeilingBytes ?? undefined)}`
      : open;

    const users = constrained(plan.connectionsBase, plan.connectionsCeiling)
      ? `${plan.connectionsBase} تا ${plan.connectionsCeiling}`
      : open;

    const bandwidth = constrained(plan.bandwidthBase, plan.bandwidthCeiling)
      ? `${plan.bandwidthBase} تا ${plan.bandwidthCeiling}`
      : open;

    return [
      this.translation.translate('renewal.plan.range.days', [days]),
      this.translation.translate('renewal.plan.range.traffic', [traffic]),
      this.translation.translate('renewal.plan.range.users', [users]),
      this.translation.translate('renewal.plan.range.bandwidth', [bandwidth]),
    ];
  }
}
