import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiBaseService, PLAN_API_URL } from '../../@services';

export interface RenewalReportRow {
  id: number;
  username: string;
  /// null = unlimited (Docs/29)
  connections?: number | null;
  days?: number | null;
  trafficBytes?: number | null;
  bandwidth?: number | null;
  /// the wallet debit; null for a renewal without one
  price?: number | null;
  created: string;
  /// display form of `created` (Persian date), filled by the server
  createdTitle: string;
}

@Injectable({ providedIn: 'root' })
export class RenewalsService extends ApiBaseService {
  list(username: string, sort: string): Observable<RenewalReportRow[]> {
    return this.getData<RenewalReportRow[]>(`${PLAN_API_URL}/renewals`, {
      username: username.trim() || undefined,
      sort,
    });
  }
}
