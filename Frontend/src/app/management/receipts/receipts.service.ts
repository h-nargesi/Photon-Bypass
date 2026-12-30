import { Injectable } from '@angular/core';
import { Observable, of } from 'rxjs';
import { catchError, map } from 'rxjs/operators';
import { ApiResult, PagedResult, ReceiptFilter, ReceiptRow } from '../../@models';
import { ApiBaseService, ApiParam, BILLING_API_URL } from '../../@services';

/// Admin receipt review API (Docs/15 review phase): the queue, the stored
/// image, approve and reject.
@Injectable({ providedIn: 'root' })
export class ReceiptsService extends ApiBaseService {
  /// The queue page `page` (1-based) of one review state; `All` asks for every receipt.
  receipts(filter: ReceiptFilter, page: number): Observable<PagedResult<ReceiptRow>> {
    const params: ApiParam = { page, status: filter === ReceiptFilter.All ? 'all' : filter };
    return this.getData<PagedResult<ReceiptRow>>(`${BILLING_API_URL}/receipts`, params);
  }

  /// The stored image of a receipt. `download` carries the auth header and
  /// skips the error envelope: any failure resolves to `null`, and the dialog
  /// falls back to the receipt text.
  image(code: number): Observable<Blob | null> {
    return this.api.download(`${BILLING_API_URL}/receipt-image`, { code }).pipe(
      map((response) => response.body ?? null),
      catchError(() => of(null)),
    );
  }

  approve(code: number): Observable<ApiResult> {
    return this.job(`${BILLING_API_URL}/approve-receipt`, { code });
  }

  /// Rejects a receipt awaiting review: the reason is mandatory (Docs/51 §1.5).
  reject(code: number, reason: string): Observable<ApiResult> {
    return this.job(`${BILLING_API_URL}/reject-receipt`, { code, reason });
  }

  /// Rejects a previously approved credit (Docs/51 §1.5): the credit leaves
  /// the counted balance and the debt cascade follows.
  rejectApproved(code: number, reason: string): Observable<ApiResult> {
    return this.job(`${BILLING_API_URL}/reject-approved`, { code, reason });
  }
}
