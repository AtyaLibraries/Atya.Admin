import type { ReactNode } from "react";

export type BadgeTone = "success" | "warning" | "error" | "info" | "neutral";

/** Arcline badge. The label carries the meaning; colour only reinforces it. */
export function Badge({ tone = "neutral", children }: { tone?: BadgeTone; children: ReactNode }) {
  return <span className={`ar-badge ar-badge--${tone}`}>{children}</span>;
}
