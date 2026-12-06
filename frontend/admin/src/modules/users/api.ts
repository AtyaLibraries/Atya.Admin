import { api } from "../../api/client";

export interface User {
  id: string;
  email: string;
  displayName: string;
  /** ISO 8601 */
  createdAt: string;
  /** Disabled by an admin. */
  isDisabled: boolean;
  /** Temporarily locked after failed sign-ins (not disabled). */
  isLockedOut: boolean;
  /** ISO 8601; null when the user has never signed in. */
  lastSignInAt: string | null;
  roles: string[];
}

export interface UserPage {
  items: User[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export type UserSort = "email" | "displayName" | "createdAt" | "lastSignInAt";
export type SortDirection = "asc" | "desc";

export interface UserListQuery {
  page: number;
  pageSize: number;
  sort: UserSort;
  dir: SortDirection;
  search: string;
}

export interface UserInput {
  email: string;
  displayName: string;
}

const base = "/users";

export function listUsers(query: UserListQuery): Promise<UserPage> {
  const params = new URLSearchParams({
    page: String(query.page),
    pageSize: String(query.pageSize),
    sort: query.sort,
    dir: query.dir,
  });
  if (query.search) {
    params.set("search", query.search);
  }
  return api<UserPage>(`${base}?${params}`);
}

export const getUser = (id: string) => api<User>(`${base}/${encodeURIComponent(id)}`);
export const createUser = (body: UserInput & { password: string }) => api<User>(base, { method: "POST", body });
export const updateUser = (id: string, body: UserInput) => api<User>(`${base}/${encodeURIComponent(id)}`, { method: "PUT", body });
export const disableUser = (id: string) => api<void>(`${base}/${encodeURIComponent(id)}/disable`, { method: "POST" });
export const enableUser = (id: string) => api<void>(`${base}/${encodeURIComponent(id)}/enable`, { method: "POST" });
export const resetUserPassword = (id: string, newPassword: string) =>
  api<void>(`${base}/${encodeURIComponent(id)}/reset-password`, { method: "POST", body: { newPassword } });
export const revokeUserSessions = (id: string) => api<void>(`${base}/${encodeURIComponent(id)}/revoke-sessions`, { method: "POST" });
export const unlockUser = (id: string) => api<void>(`${base}/${encodeURIComponent(id)}/unlock`, { method: "POST" });
