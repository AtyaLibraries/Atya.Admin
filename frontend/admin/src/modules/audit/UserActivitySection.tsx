import { AuditTargetSection } from "./AuditTargetSection";

/** Activity on a user account (the user is the target). Show only with `audit.read`. */
export function UserActivitySection({ userId }: { userId: string }) {
  return <AuditTargetSection title="Activity" targetType="user" targetId={userId} />;
}
