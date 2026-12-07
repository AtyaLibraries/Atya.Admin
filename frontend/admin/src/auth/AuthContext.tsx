import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { api, ApiError, onUnauthorized } from "../api/client";

export interface CurrentUser {
  id: string;
  email: string;
  displayName: string;
  /** Effective permissions. For hiding UI only: the server enforces every permission itself. */
  permissions: string[];
}

/** Required for everything in the admin except signing in and out. */
export const ADMIN_ACCESS = "admin.access";

type SessionState =
  | { status: "loading" }
  | { status: "error"; message: string }
  /** `ended` is true when a signed-in session was ended by the server (timeout, password change, disabled account). */
  | { status: "anonymous"; ended?: boolean }
  | { status: "authenticated"; user: CurrentUser };

interface AuthContextValue {
  session: SessionState;
  login(email: string, password: string, rememberMe: boolean): Promise<void>;
  logout(): Promise<void>;
  reload(): void;
  /** Replaces the signed-in user, e.g. after a profile change. No-op when nobody is signed in. */
  setUser(user: CurrentUser): void;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<SessionState>({ status: "loading" });

  const statusRef = useRef(session.status);
  statusRef.current = session.status;

  // A 401 while the app thinks it is signed in means the session ended: show the login page once, with a message.
  useEffect(() => {
    onUnauthorized(() => {
      if (statusRef.current === "authenticated") {
        statusRef.current = "anonymous";
        setSession({ status: "anonymous", ended: true });
      }
    });
    return () => onUnauthorized(null);
  }, []);

  const reload = useCallback(() => {
    setSession({ status: "loading" });
    api<CurrentUser>("/auth/me")
      .then((user) => setSession({ status: "authenticated", user }))
      .catch((error: unknown) => {
        if (error instanceof ApiError && error.status === 401) {
          setSession({ status: "anonymous" });
        } else {
          setSession({ status: "error", message: error instanceof Error ? error.message : "Unknown error" });
        }
      });
  }, []);

  useEffect(reload, [reload]);

  const login = useCallback(async (email: string, password: string, rememberMe: boolean) => {
    const user = await api<CurrentUser>("/auth/login", { method: "POST", body: { email, password, rememberMe } });
    setSession({ status: "authenticated", user });
  }, []);

  const logout = useCallback(async () => {
    await api<void>("/auth/logout", { method: "POST" });
    setSession({ status: "anonymous" });
  }, []);

  const setUser = useCallback((user: CurrentUser) => {
    setSession((current) => (current.status === "authenticated" ? { status: "authenticated", user } : current));
  }, []);

  const value = useMemo(() => ({ session, login, logout, reload, setUser }), [session, login, logout, reload, setUser]);
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (!value) {
    throw new Error("useAuth must be used inside <AuthProvider>");
  }
  return value;
}

/** True when the signed-in user holds `permission`. UX only; the server checks every request. */
export function useCan(permission: string | undefined): boolean {
  const { session } = useAuth();
  if (!permission) {
    return true;
  }
  return session.status === "authenticated" && session.user.permissions.includes(permission);
}
