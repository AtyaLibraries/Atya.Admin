import { useEffect, useRef, useState } from "react";

/** Renders `value` as a QR code on a canvas (no inline styles or scripts; works under the strict CSP). */
export function QrCode({ value, label }: { value: string; label: string }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    let cancelled = false;
    // Loaded on demand: only the setup screen needs it.
    import("qrcode")
      .then(({ toCanvas }) => {
        if (!cancelled && canvas.current) {
          // Black on white is what scanners need, in light and dark themes alike.
          return toCanvas(canvas.current, value, { width: 192, margin: 2, errorCorrectionLevel: "M" });
        }
      })
      .catch(() => !cancelled && setFailed(true));
    return () => {
      cancelled = true;
    };
  }, [value]);

  if (failed) {
    return <p className="ar-muted">The QR code could not be drawn. Enter the key instead.</p>;
  }
  return <canvas ref={canvas} className="ar-qr__canvas" role="img" aria-label={label} />;
}
