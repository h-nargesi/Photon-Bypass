import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiResult } from '../../@models';
import { ApiBaseService, USER_GROUP_API_URL } from '../../@services';

export interface UserGroupRow {
  id: number;
  code: string;
  title: string;
  threshold?: number | null;
  isSystem: boolean;
  createdTitle: string;
}

export interface SaveUserGroup {
  id?: number;
  code?: string;
  title: string;
  threshold?: number | null;
}

@Injectable({ providedIn: 'root' })
export class GroupsService extends ApiBaseService {
  list(): Observable<UserGroupRow[]> {
    return this.getData<UserGroupRow[]>(`${USER_GROUP_API_URL}/list`);
  }

  save(model: SaveUserGroup): Observable<ApiResult> {
    return this.job(`${USER_GROUP_API_URL}/save`, model);
  }

  delete(id: number): Observable<ApiResult> {
    return this.job(`${USER_GROUP_API_URL}/delete`, { id });
  }
}
