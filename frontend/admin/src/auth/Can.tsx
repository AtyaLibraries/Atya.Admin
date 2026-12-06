import type { ReactNode } from "react";
import { useCan } from "./AuthContext";

/** Renders children only for users who hold `permission` (UX only; the server enforces). */
export function Can({ permission, children, fallback = null }: { permission: string; children: ReactNode; fallback?: ReactNode }) {
  return useCan(permission) ? children : fallback;
}
