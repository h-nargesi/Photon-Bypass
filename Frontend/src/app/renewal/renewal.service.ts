import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import {
  RenewalRequest,
  NewAccountRequest,
  PlanChoice,
  PlanInfo,
  PriceModel,
  RealmChoice,
  RenewalResult,
  ShowMessageCase,
  EstimateResult,
} from '../@models';
import {
  ApiBaseService,
  ApiParam,
  BASICS_API_URL,
  PLAN_API_URL,
} from '../@services';

@Injectable({ providedIn: 'root' })
export class RenewalService extends ApiBaseService {
  info(accountId?: number): Observable<PlanInfo> {
    return this.getData<PlanInfo>(`${PLAN_API_URL}/plan-info`, accountId ? { accountId } as ApiParam : undefined);
  }

  realms(): Observable<RealmChoice[]> {
    return this.getData<RealmChoice[]>(`${PLAN_API_URL}/realms`);
  }

  /// The purchasable plans of the caller's group (Docs/34 D1): with an
  /// accountId the realm defaults to the account's, a stale re-pick sends
  /// its own; without one the realm decides alone (first purchase) and
  /// `target` prices the on-behalf owner's group (Docs/44).
  plans(accountId?: number, realmId?: number, target?: string): Observable<PlanChoice[]> {
    const params: ApiParam = { accountId, realmId, target };
    return this.getData<PlanChoice[]>(`${PLAN_API_URL}/plans`, params);
  }

  /// The next VPN username suggestion: of the acting user, or of the
  /// on-behalf `target` (Docs/44) — the base is the account owner's prefix.
  suggestUsername(target?: string): Observable<string> {
    const params: ApiParam = { target };
    return this.getData<string>(`${PLAN_API_URL}/suggest-username`, params);
  }

  prices(): Observable<PriceModel[]> {
    return this.getData<PriceModel[]>(`${BASICS_API_URL}/prices`);
  }

  estimate(plan: RenewalRequest): Observable<EstimateResult> {
    return this.postData<EstimateResult>(`${PLAN_API_URL}/estimate`, plan, {
      show_message: ShowMessageCase.errors,
    });
  }

  renewal(plan: RenewalRequest): Observable<RenewalResult> {
    return this.postData<RenewalResult>(`${PLAN_API_URL}/renewal`, plan);
  }

  newAccount(request: NewAccountRequest): Observable<RenewalResult> {
    return this.postData<RenewalResult>(`${PLAN_API_URL}/new-account`, request);
  }
}
