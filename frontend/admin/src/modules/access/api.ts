import { api } from "../../api/client";

export interface Role {
  id: string;
  name: string;
  description: string | null;
  /** The built-in super-admin role: read-only. */
  isBuiltIn: boolean;
  /** Sorted. For super-admin: every declared permission. */
  permissions: string[];
  /** Stale permission claims (no longer declared by any module), sorted. */
  unknownPermissions: string[];
  userCount: number;
  concurrencyStamp: string;
}

export interface RoleRef {
  id: string;
  name: string;
  isBuiltIn: boolean;
}

export interface RoleCreateInput {
  name: string;
  description?: string | null;
  permissions: string[];
}

export interface RoleUpdateInput extends RoleCreateInput {
  concurrencyStamp: string;
}

const base = "/access";
const rolePath = (id: string) => `${base}/roles/${encodeURIComponent(id)}`;
const userRolesPath = (userId: string) => `${base}/users/${encodeURIComponent(userId)}/roles`;

export const listRoles = () => api<Role[]>(`${base}/roles`);
export const getRole = (id: string) => api<Role>(rolePath(id));
export const createRole = (body: RoleCreateInput) => api<Role>(`${base}/roles`, { method: "POST", body });
export const updateRole = (id: string, body: RoleUpdateInput) => api<Role>(rolePath(id), { method: "PUT", body });
export const deleteRole = (id: string) => api<void>(rolePath(id), { method: "DELETE" });
export const getUserRoles = (userId: string) => api<RoleRef[]>(userRolesPath(userId));
export const setUserRoles = (userId: string, roleIds: string[]) => api<RoleRef[]>(userRolesPath(userId), { method: "PUT", body: { roleIds } });

export interface EffectivePermission {
  name: string;
  displayName: string;
  isDangerous: boolean;
  /** Names of the roles that grant it, sorted. */
  sources: string[];
}

export const duplicateRole = (id: string, name: string) => api<Role>(`${rolePath(id)}/duplicate`, { method: "POST", body: { name } });
export const getEffectivePermissions = (userId: string) => api<EffectivePermission[]>(`${base}/users/${encodeURIComponent(userId)}/effective-permissions`);
