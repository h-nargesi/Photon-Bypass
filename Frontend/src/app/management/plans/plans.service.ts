import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiResult, RealmRow } from '../../@models';
import { ApiBaseService, PRICING_PLAN_API_URL, REALM_API_URL } from '../../@services';

/// Admin pricing-plan row (`PricingPlanRowModel`, Docs/32). Traffic is bytes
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

/// Save payload (`SavePricingPlanModel`, Docs/32). `name` and `groupId` are
/// create-only; traffic axes are bytes; null and empty `realmIds` are the same.
export interface SavePricingPlan {
  id?: number;
  groupId?: number;
  name?: string;
  title: string;
  description: string;
  calculatorCode: string;
  active: boolean;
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

/// Admin pricing-plan CRUD API (Docs/32) plus the realm picker of its form.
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
}
