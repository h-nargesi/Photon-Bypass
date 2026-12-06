import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiResult, ApiResultData, RealmRow, ShowMessageCase } from '../../@models';
import { ApiBaseService, PRICING_PLAN_API_URL, REALM_API_URL } from '../../@services';

/// Admin pricing-plan row (`PricingPlanRowModel`, Docs/33). Traffic is bytes
/// on the wire; the form converts to/from GB (Docs/24 D8).
export interface PricingPlanRow {
  id: number;
  groupId: number;
  groupCode: string;
  groupTitle: string;
  name: string;
  title: string;
  description: string;
  calculatorCode: string;
  active: boolean;
  isSystem: boolean;
  /// Docs/39: the time window starts at the first authentication.
  startsOnFirstAuth: boolean;
  /// Use-it-or-lose-it bound in days (Docs/39 D2); null when not first-auth.
  activationDeadlineDays?: number | null;
  daysBase?: number | null;
  daysCeiling?: number | null;
  trafficBase?: number | null;
  trafficCeiling?: number | null;
  connectionsBase?: number | null;
  connectionsCeiling?: number | null;
  bandwidthBase?: number | null;
  bandwidthCeiling?: number | null;
  realmIds: number[];
  createdTitle: string;
}

/// Save payload (`SavePricingPlanModel`, Docs/33). `name` and `groupId` are
/// create-only; traffic axes are bytes; null and empty `realmIds` are the same.
export interface SavePricingPlan {
  id?: number;
  groupId?: number;
  name?: string;
  title: string;
  description: string;
  calculatorCode: string;
  active: boolean;
  /// Docs/39: the first-auth lifecycle and its activation deadline.
  startsOnFirstAuth: boolean;
  activationDeadlineDays?: number | null;
  daysBase?: number | null;
  daysCeiling?: number | null;
  trafficBase?: number | null;
  trafficCeiling?: number | null;
  connectionsBase?: number | null;
  connectionsCeiling?: number | null;
  bandwidthBase?: number | null;
  bandwidthCeiling?: number | null;
  realmIds?: number[] | null;
}

/// Calculator tester payload (`TestPricingPlanModel`, Docs/33 D10): the
/// draft script of the textarea plus the input to probe it with. Traffic is
/// bytes on the wire; null means unset.
export interface TestCalculatorModel {
  calculatorCode: string;
  groupId: number;
  /// the edited plan's id; 0 while the plan is being created
  planId?: number;
  users?: number | null;
  days?: number | null;
  trafficBytes?: number | null;
  bandwidth?: number | null;
  stateUsers?: number | null;
  stateDays?: number | null;
  stateTrafficBytes?: number | null;
  stateBandwidth?: number | null;
}

/// Calculator tester result (`PlanQuote`, Docs/33 D10). Traffic is bytes on
/// the wire; null on a limit axis means unlimited, null on the burst means
/// no burst (Docs/37 D2).
export interface PlanQuote {
  price: number;
  days?: number | null;
  connections?: number | null;
  trafficBytes?: number | null;
  bandwidth?: number | null;
  bandwidthBurst?: number | null;
}

/// Admin pricing-plan CRUD API (Docs/33) plus the realm picker of its form.
@Injectable({ providedIn: 'root' })
export class PlansService extends ApiBaseService {
  list(): Observable<PricingPlanRow[]> {
    return this.getData<PricingPlanRow[]>(`${PRICING_PLAN_API_URL}/list`);
  }

  save(model: SavePricingPlan): Observable<ApiResult> {
    return this.job(`${PRICING_PLAN_API_URL}/save`, model);
  }

  delete(id: number): Observable<ApiResult> {
    return this.job(`${PRICING_PLAN_API_URL}/delete`, { id });
  }

  realms(): Observable<RealmRow[]> {
    return this.getData<RealmRow[]>(`${REALM_API_URL}/list`);
  }

  /// Runs the textarea's draft script — uncached, never the plan's live
  /// calculator — and returns the quote a purchase would see (Docs/33 D10).
  /// A probe, not a mutation: errors surface through the global toast, a
  /// success stays silent.
  test(model: TestCalculatorModel): Observable<ApiResultData<PlanQuote>> {
    return this.post<PlanQuote>(`${PRICING_PLAN_API_URL}/test`, model, {
      show_message: ShowMessageCase.errors,
    });
  }
}
