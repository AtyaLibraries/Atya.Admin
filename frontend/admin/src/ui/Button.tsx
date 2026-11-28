import type { ButtonHTMLAttributes, ReactNode } from "react";

type Variant = "primary" | "secondary" | "ghost" | "danger";

interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: Variant;
  loading?: boolean;
  icon?: ReactNode;
  block?: boolean;
}

/** Arcline button: button.primary | secondary | ghost | danger, with a loading state. */
export function Button({ variant = "secondary", loading = false, icon, block, children, disabled, className, ...rest }: ButtonProps) {
  const classes = ["ar-button", `ar-button--${variant}`, block ? "ar-button--block" : "", className ?? ""].join(" ").trim();
  return (
    <button type="button" className={classes} disabled={disabled || loading} aria-busy={loading || undefined} {...rest}>
      {loading ? <span className="ar-spinner ar-spinner--sm" aria-hidden="true" /> : icon}
      {children && <span>{children}</span>}
    </button>
  );
}

interface IconButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  label: string;
  children: ReactNode;
}

/** Arcline button.icon — square, label exposed to assistive tech and as a tooltip. */
export function IconButton({ label, children, className, ...rest }: IconButtonProps) {
  return (
    <button type="button" className={`ar-icon-button ${className ?? ""}`.trim()} aria-label={label} title={label} {...rest}>
      {children}
    </button>
  );
}
