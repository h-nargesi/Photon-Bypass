import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { HistoryRecord, PagedResult } from '../@models';
import { ACCOUNT_API_URL, ApiBaseService } from '../@services';

@Injectable({ providedIn: 'root' })
export class HistoryService extends ApiBaseService {
  load(
    target?: string,
    from?: number,
    to?: number
  ): Observable<HistoryRecord[]> {
    return this.getData<HistoryRecord[]>(`${ACCOUNT_API_URL}/history`, { target, from, to });
  }

  /// Admin all-records listing (Docs/43 D1): server-paged, newest first,
  /// with the optional search term and date window (null/undefined are not sent).
  loadAll(
    page: number,
    search?: string,
    from?: number,
    to?: number
  ): Observable<PagedResult<HistoryRecord>> {
    return this.getData<PagedResult<HistoryRecord>>(
      `${ACCOUNT_API_URL}/history/all`,
      { page, search: search || undefined, from, to }
    );
  }
}

