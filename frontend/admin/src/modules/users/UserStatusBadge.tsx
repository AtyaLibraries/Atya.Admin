import { Badge } from "../../ui/Badge";
import type { User } from "./api";

/** Disabled wins over Locked: a disabled account stays disabled whatever its lockout state. */
export function UserStatusBadge({ user }: { user: Pick<User, "isDisabled" | "isLockedOut"> }) {
  if (user.isDisabled) {
    return <Badge tone="neutral">Disabled</Badge>;
  }
  if (user.isLockedOut) {
    return <Badge tone="warning">Locked</Badge>;
  }
  return <Badge tone="success">Active</Badge>;
}
