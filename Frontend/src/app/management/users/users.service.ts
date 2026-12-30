import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import {
  PanelUserType,
  PanelUserStatus,
  VpnAccountStatus,
  ApiResult,
  CreateUserModel,
  PagedResult,
  UserRow,
} from '../../@models';
import { ApiBaseService, ApiParam, USER_API_URL } from '../../@services';

/// Manager/admin user management API (Docs/20 phase 4, Docs/40).
@Injectable({ providedIn: 'root' })
export class UsersService extends ApiBaseService {
  list(search?: string, page: number = 1): Observable<PagedResult<UserRow>> {
    // build conditionally — null params would serialize as the literal "null"
    const params: ApiParam = { page };
    if (search) params['search'] = search;
    return this.getData<PagedResult<UserRow>>(
      `${USER_API_URL}/list`,
      params,
    );
  }

  create(model: CreateUserModel): Observable<ApiResult> {
    return this.job(`${USER_API_URL}/create`, model);
  }

  setPassword(target: string, password: string): Observable<ApiResult> {
    return this.job(`${USER_API_URL}/set-password`, { target, password });
  }

  /// Docs/40: sets the target's ladder value (replaces set-role +
  /// set-self-service).
  setType(target: string, type: PanelUserType): Observable<ApiResult> {
    return this.job(`${USER_API_URL}/set-type`, { target, type });
  }

  setOwner(target: string, owner: string | null): Observable<ApiResult> {
    return this.job(`${USER_API_URL}/set-owner`, { target, owner });
  }

  /// Docs/42: sets (or clears with null) the target's account prefix — the
  /// namespace root of its future VPN usernames. Admin-only.
  setPrefix(target: string, prefix: string | null): Observable<ApiResult> {
    return this.job(`${USER_API_URL}/set-prefix`, { target, prefix });
  }

  setGroup(target: string, groupId: number): Observable<ApiResult> {
    return this.job(`${USER_API_URL}/set-group`, { target, groupId });
  }

  /// Docs/51 §4: sets (or clears with null) the target's personal threshold
  /// override — a set value wins over the group floor. Admin-only.
  setPersonalThreshold(target: string, threshold: number | null): Observable<ApiResult> {
    return this.job(`${USER_API_URL}/set-personal-threshold`, { target, threshold });
  }

  /// Panel-level status (Docs/22 D12): portal axis only.
  setStatus(target: string, status: PanelUserStatus): Observable<ApiResult> {
    return this.job(`${USER_API_URL}/set-status`, { target, status });
  }

  /// VPN-level status (Docs/22 D12): per-account suspension/activation.
  setAccountStatus(accountId: number, status: VpnAccountStatus): Observable<ApiResult> {
    return this.job(`${USER_API_URL}/set-account-status`, { accountId, status });
  }
}
