import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import {
  ApiResult,
  ApiResultData,
  RealmRow,
  SaveRealm,
  SaveServer,
  ServerConfigModel,
  ServerConnectionReport,
  ServerConnectionTest,
  ServerRow,
  ShowMessageCase,
} from '../../@models';
import { ApiBaseService, REALM_API_URL, SERVER_API_URL, TranslationService } from '../../@services';

/// Admin server CRUD API (Docs/20 phase 5, D8), its config modal (Docs/20 D2–D5) and its connection test (Docs/25 D8).
@Injectable({ providedIn: 'root' })
export class ServersService extends ApiBaseService {
  list(): Observable<ServerRow[]> {
    return this.getData<ServerRow[]>(`${SERVER_API_URL}/list`);
  }

  create(model: SaveServer): Observable<ApiResult> {
    return this.job(`${SERVER_API_URL}/create`, model);
  }

  update(model: SaveServer): Observable<ApiResult> {
    return this.job(`${SERVER_API_URL}/update`, model);
  }

  setActive(id: number, active: boolean): Observable<ApiResult> {
    return this.job(`${SERVER_API_URL}/set-active`, { id, active });
  }

  /// The masked config of a row (Docs/20 D3): secrets are masked and the private key omitted; the server answers with no-store.
  /// The envelope is kept on purpose: a refused read has no data and must not pass for a row without config.
  config(id: number): Observable<ApiResultData<ServerConfigModel>> {
    return this.get<ServerConfigModel>(`${SERVER_API_URL}/config?id=${id}`);
  }

  /// Replaces the config of a row: an untouched mask keeps the stored secret, the stored key is kept (Docs/20 D3, D5).
  setConfig(id: number, config: unknown): Observable<ApiResult> {
    return this.job(`${SERVER_API_URL}/set-config`, { id, config });
  }

  /// Stores the private key of a row; null removes it (Docs/20 D5).
  setSshKey(id: number, privateKey: string | null): Observable<ApiResult> {
    return this.job(`${SERVER_API_URL}/set-ssh-key`, { id, privateKey });
  }

  realms(): Observable<RealmRow[]> {
    return this.getData<RealmRow[]>(`${REALM_API_URL}/list`);
  }

  saveRealm(model: SaveRealm): Observable<ApiResult> {
    return this.job(`${REALM_API_URL}/save`, model);
  }

  /// Tests a server without saving anything; only a refused request is toasted, the report is rendered by the caller.
  testConnection(model: ServerConnectionTest): Observable<ApiResultData<ServerConnectionReport>> {
    return this.post<ServerConnectionReport>(`${SERVER_API_URL}/test-connection`, model, {
      title: TranslationService.translate('management.servers.modals.test-title'),
      show_message: ShowMessageCase.errors,
    });
  }
}
