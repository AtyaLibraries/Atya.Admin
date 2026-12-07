import { useEffect, useRef, useState } from "react";
import { useSearchParams } from "react-router";
import { Alert } from "../../ui/Alert";
import { Spinner } from "../../ui/Spinner";
import { confirmEmail, INVALID_LINK } from "./api";
import { BackToSignIn, PublicCard } from "./PublicCard";

export function ConfirmEmailPage() {
  const [params] = useSearchParams();
  const userId = params.get("user") ?? "";
  const token = params.get("token") ?? "";
  const [result, setResult] = useState<{ ok: boolean; message: string } | null>(userId && token ? null : { ok: false, message: INVALID_LINK });
  // The link works once: guard against the double effect run of React strict mode.
  const started = useRef(false);

  useEffect(() => {
    if (!userId || !token || started.current) return;
    started.current = true;
    confirmEmail(userId, token)
      .then(() => setResult({ ok: true, message: "Your email address is confirmed." }))
      .catch((failure: unknown) => setResult({ ok: false, message: failure instanceof Error ? failure.message : INVALID_LINK }));
  }, [userId, token]);

  return (
    <PublicCard title="Confirm email">
      {result === null ? (
        <Spinner label="Confirming your email address" />
      ) : (
        <>
          <Alert tone={result.ok ? "success" : "error"}>{result.message}</Alert>
          <BackToSignIn label="Go to sign in" />
        </>
      )}
    </PublicCard>
  );
}
