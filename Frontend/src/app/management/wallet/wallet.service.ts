import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiResult, PagedResult, WalletTransaction } from '../../@models';
import { ApiBaseService, ApiParam, BILLING_API_URL, WALLET_API_URL } from '../../@services';

/// Admin wallet credit and history API (Docs/51 §1.2–§1.4, Docs/53 §2.4/§2.5).
@Injectable({ providedIn: 'root' })
export class WalletService extends ApiBaseService {
  /** Records a bank receipt the user gave the admin: evidence attached, credit counted at once. */
  adminDeposit(
    target: string,
    amount: number,
    file: File | undefined,
    text: string | undefined,
  ): Observable<ApiResult> {
    const form = new FormData();
    form.append('amount', amount.toString());
    form.append('target', target);
    if (file) form.append('file', file, file.name);
    if (text) form.append('text', text);

    return this.job(`${BILLING_API_URL}/admin-deposit`, form);
  }

  /** Records a gift: ordinary credit without a receipt. */
  gift(target: string, amount: number): Observable<ApiResult> {
    return this.job(`${BILLING_API_URL}/gift`, { target, amount });
  }

  history(
    target?: string,
    page: number = 1,
  ): Observable<PagedResult<WalletTransaction>> {
    // build conditionally — null params would serialize as the literal "null"
    const params: ApiParam = { page };
    if (target) params['target'] = target;
    return this.getData<PagedResult<WalletTransaction>>(
      `${WALLET_API_URL}/history`,
      params,
    );
  }
}
