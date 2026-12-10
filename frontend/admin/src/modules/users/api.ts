import { api } from "../../api/client";
import type { SessionInfo } from "../../account/SessionsTable";
import type { ProfileValues } from "../../profile/api";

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
  /** Invited and has not accepted yet (no password). */
  isInvited: boolean;
  /** ISO 8601; null when not invited. */
  invitedAt: string | null;
  /** Not part of the Step 8 contract for this API; when the server sends it, the page hides "Send verification email" for confirmed users. */
  emailConfirmed?: boolean;
  /** Values of the ShowInList profile fields, by field key. */
  profile?: ProfileValues;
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
  /** Role name filter; empty = all roles. */
  role: string;
  /** Profile field key filter (a ShowInList field) with its value; empty = no filter. */
  field?: string;
  fieldValue?: string;
}

export interface UserInput {
  email: string;
  displayName: string;
}

export interface InviteInput {
  email: string;
  displayName: string;
  roleIds?: string[];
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
  if (query.role) {
    params.set("role", query.role);
  }
  if (query.field && query.fieldValue) {
    params.set("field", query.field);
    params.set("fieldValue", query.fieldValue);
  }
  return api<UserPage>(`${base}?${params}`);
}

export const getUser = (id: string) => api<User>(`${base}/${encodeURIComponent(id)}`);
export const createUser = (body: UserInput & { password: string }) => api<User>(base, { method: "POST", body });
export const updateUser = (id: string, body: UserInput) => api<User>(`${base}/${encodeURIComponent(id)}`, { method: "PUT", body });
export const deleteUser = (id: string) => api<void>(`${base}/${encodeURIComponent(id)}`, { method: "DELETE" });
export const disableUser = (id: string) => api<void>(`${base}/${encodeURIComponent(id)}/disable`, { method: "POST" });
export const enableUser = (id: string) => api<void>(`${base}/${encodeURIComponent(id)}/enable`, { method: "POST" });
export const resetUserPassword = (id: string, newPassword: string) =>
  api<void>(`${base}/${encodeURIComponent(id)}/reset-password`, { method: "POST", body: { newPassword } });
export const revokeUserSessions = (id: string) => api<void>(`${base}/${encodeURIComponent(id)}/revoke-sessions`, { method: "POST" });
export const unlockUser = (id: string) => api<void>(`${base}/${encodeURIComponent(id)}/unlock`, { method: "POST" });

/** Every AspNetUsers column the admin may see (needs `users.advanced`). Password hash and security stamp are never sent. */
export interface UserAccount {
  id: string;
  displayName: string;
  createdAt: string;
  lastSignInAt: string | null;
  userName: string;
  normalizedUserName: string;
  email: string;
  normalizedEmail: string;
  emailConfirmed: boolean;
  phoneNumber: string | null;
  phoneNumberConfirmed: boolean;
  twoFactorEnabled: boolean;
  lockoutEnabled: boolean;
  /** ISO 8601 UTC; null when not locked. */
  lockoutEnd: string | null;
  accessFailedCount: number;
  hasPassword: boolean;
  isDisabled: boolean;
  concurrencyStamp: string;
}

export interface UserAccountInput {
  concurrencyStamp: string;
  emailConfirmed: boolean;
  phoneNumber: string | null;
  phoneNumberConfirmed: boolean;
  twoFactorEnabled: boolean;
  lockoutEnabled: boolean;
  lockoutEnd: string | null;
  accessFailedCount: number;
}

export interface UserClaim {
  type: string;
  value: string;
  /** Managed by the platform: cannot be added, changed or removed. */
  isReserved: boolean;
}

export interface UserClaimInput {
  type: string;
  value: string;
}

const userPath = (id: string) => `${base}/${encodeURIComponent(id)}`;

export const getUserAccount = (id: string) => api<UserAccount>(`${userPath(id)}/account`);
export const updateUserAccount = (id: string, body: UserAccountInput) => api<UserAccount>(`${userPath(id)}/account`, { method: "PUT", body });
export const listUserClaims = (id: string) => api<UserClaim[]>(`${userPath(id)}/claims`);
export const addUserClaim = (id: string, body: UserClaimInput) => api<UserClaim>(`${userPath(id)}/claims`, { method: "POST", body });
export const replaceUserClaim = (id: string, body: UserClaimInput & { currentType: string; currentValue: string }) =>
  api<UserClaim>(`${userPath(id)}/claims`, { method: "PUT", body });
export const removeUserClaim = (id: string, body: UserClaimInput) => api<void>(`${userPath(id)}/claims/remove`, { method: "POST", body });

export interface UserPasskey {
  id: string;
  name: string;
  /** ISO 8601 */
  createdAt: string;
}

export const listUserPasskeys = (id: string) => api<UserPasskey[]>(`${userPath(id)}/passkeys`);
export const removeUserPasskey = (id: string, passkeyId: string) => api<void>(`${userPath(id)}/passkeys/${encodeURIComponent(passkeyId)}`, { method: "DELETE" });

export const listUserSessions = (id: string) => api<SessionInfo[]>(`${userPath(id)}/sessions`);
export const revokeUserSession = (id: string, sessionId: string) => api<void>(`${userPath(id)}/sessions/${encodeURIComponent(sessionId)}`, { method: "DELETE" });

export const inviteUser = (body: InviteInput) => api<User>(`${base}/invite`, { method: "POST", body });
export const resendInvitation = (id: string) => api<void>(`${userPath(id)}/invite/resend`, { method: "POST" });
export const revokeInvitation = (id: string) => api<void>(`${userPath(id)}/invite/revoke`, { method: "POST" });
export const sendUserVerification = (id: string) => api<void>(`${userPath(id)}/email/send-verification`, { method: "POST" });

export interface UserSummary {
  total: number;
  enabled: number;
  disabled: number;
  pendingInvitations: number;
}

export const getUserSummary = () => api<UserSummary>(`${base}/summary`);

export type SecuritySection = "admins-without-two-factor" | "unused-accounts" | "locked-accounts" | "unused-roles";

export interface SecurityReportCounts {
  adminsWithoutTwoFactor: number;
  unusedAccounts: number;
  lockedAccounts: number;
  unusedRoles: number;
  unusedDays: number;
}

export interface SecurityUserRow {
  id: string;
  email: string;
  displayName: string;
  roles: string[];
  createdAt: string;
  lastSignInAt: string | null;
  /** Only for locked accounts. */
  lockoutEnd: string | null;
}

export interface SecurityRoleRow {
  id: string;
  name: string;
  description: string | null;
}

export interface SecurityPage<T> {
  items: T[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export const getSecurityReport = () => api<SecurityReportCounts>(`${base}/security-report`);

export function getSecuritySection<T extends SecurityUserRow | SecurityRoleRow>(section: SecuritySection, page: number, pageSize = 20) {
  return api<SecurityPage<T>>(`${base}/security-report/${section}?${new URLSearchParams({ page: String(page), pageSize: String(pageSize) })}`);
}
