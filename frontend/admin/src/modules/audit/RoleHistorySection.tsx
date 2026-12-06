import { AuditTargetSection } from "./AuditTargetSection";

/** Audit history of a role (the role is the target). Show only with `audit.read`. */
export function RoleHistorySection({ roleId }: { roleId: string }) {
  return <AuditTargetSection title="History" targetType="role" targetId={roleId} />;
}
