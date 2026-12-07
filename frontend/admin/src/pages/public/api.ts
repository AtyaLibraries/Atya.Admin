import { api } from "../../api/client";
import type { CurrentUser } from "../../auth/AuthContext";

export const INVALID_LINK = "This link is invalid or has expired.";
export const INVALID_INVITATION = "This invitation link is invalid or has expired.";
export const FORGOT_CONFIRMATION = "If an account exists for that email, we sent a link to reset the password.";

export const checkInvitation = (userId: string, token: string) => api<{ email: string; displayName: string }>("/auth/invitation/check", { method: "POST", body: { userId, token } });
export const acceptInvitation = (userId: string, token: string, password: string) => api<CurrentUser>("/auth/invitation/accept", { method: "POST", body: { userId, token, password } });
export const forgotPassword = (email: string) => api<unknown>("/auth/password/forgot", { method: "POST", body: { email } });
export const resetPassword = (userId: string, token: string, newPassword: string) => api<void>("/auth/password/reset", { method: "POST", body: { userId, token, newPassword } });
export const confirmEmail = (userId: string, token: string) => api<void>("/auth/email/confirm", { method: "POST", body: { userId, token } });
