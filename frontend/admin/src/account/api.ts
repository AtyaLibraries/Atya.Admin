import { api } from "../api/client";

export interface TwoFactorStatus {
  enabled: boolean;
  recoveryCodesLeft: number;
  browserRemembered: boolean;
}

export interface TwoFactorSetup {
  /** Grouped in blocks of 4 for reading. */
  sharedKey: string;
  /** otpauth:// URI for the QR code. */
  authenticatorUri: string;
}

export interface Passkey {
  id: string;
  name: string;
  /** ISO 8601 */
  createdAt: string;
}

export const getTwoFactor = () => api<TwoFactorStatus>("/account/two-factor");
export const startTwoFactorSetup = () => api<TwoFactorSetup>("/account/two-factor/setup", { method: "POST" });
export const enableTwoFactor = (code: string) => api<{ recoveryCodes: string[] }>("/account/two-factor/enable", { method: "POST", body: { code } });
export const disableTwoFactor = (currentPassword: string) => api<void>("/account/two-factor/disable", { method: "POST", body: { currentPassword } });
export const newRecoveryCodes = (currentPassword: string) => api<{ recoveryCodes: string[] }>("/account/two-factor/recovery-codes", { method: "POST", body: { currentPassword } });
export const forgetBrowser = () => api<void>("/account/two-factor/forget-browser", { method: "POST" });

export const listPasskeys = () => api<Passkey[]>("/account/passkeys");
/** The server returns the WebAuthn options either as an object or as a JSON string. */
export const passkeyCreationOptions = () => api<unknown>("/account/passkeys/creation-options", { method: "POST" });
export const addPasskey = (credential: unknown, name: string) => api<Passkey>("/account/passkeys", { method: "POST", body: { credential, name } });
export const renamePasskey = (id: string, name: string) => api<void>(`/account/passkeys/${encodeURIComponent(id)}`, { method: "PUT", body: { name } });
export const removePasskey = (id: string) => api<void>(`/account/passkeys/${encodeURIComponent(id)}`, { method: "DELETE" });

/** Passkey sign-in options for the login page; `email` is optional (discoverable credentials). */
export const passkeyRequestOptions = (email?: string) => api<unknown>("/auth/passkey/request-options", { method: "POST", body: { email: email || undefined } });
