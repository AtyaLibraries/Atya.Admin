/** Thin wrappers over the WebAuthn JSON helpers. Nothing here touches the DOM beyond `navigator.credentials`. */

export class PasskeyCancelled extends Error {
  constructor() {
    super("Cancelled");
  }
}

export class PasskeyUnsupported extends Error {}

/** True when the browser has WebAuthn at all (used to show or hide the passkey buttons). */
export function passkeysAvailable(): boolean {
  return typeof window !== "undefined" && "PublicKeyCredential" in window && typeof navigator.credentials?.create === "function";
}

function jsonHelpersMissing(): PasskeyUnsupported {
  return new PasskeyUnsupported("This browser cannot use passkeys with Atya Admin. Update it to a recent version of Chrome, Edge, Safari or Firefox.");
}

function asObject(options: unknown): Record<string, unknown> {
  return (typeof options === "string" ? JSON.parse(options) : options) as Record<string, unknown>;
}

/** A dismissed or timed-out browser prompt is not an error worth showing. */
function rethrow(failure: unknown): never {
  if (failure instanceof DOMException && (failure.name === "NotAllowedError" || failure.name === "AbortError")) {
    throw new PasskeyCancelled();
  }
  throw failure;
}

/** Creates a passkey and returns the credential as JSON for the server. */
export async function createPasskey(options: unknown): Promise<unknown> {
  if (typeof PublicKeyCredential.parseCreationOptionsFromJSON !== "function") {
    throw jsonHelpersMissing();
  }
  try {
    const publicKey = PublicKeyCredential.parseCreationOptionsFromJSON(asObject(options) as unknown as PublicKeyCredentialCreationOptionsJSON);
    const credential = await navigator.credentials.create({ publicKey });
    if (!(credential instanceof PublicKeyCredential)) {
      throw new PasskeyCancelled();
    }
    return credential.toJSON();
  } catch (failure) {
    return rethrow(failure);
  }
}

/** Asks the browser for a passkey assertion and returns it as JSON for the server. */
export async function getPasskey(options: unknown): Promise<unknown> {
  if (typeof PublicKeyCredential.parseRequestOptionsFromJSON !== "function") {
    throw jsonHelpersMissing();
  }
  try {
    const publicKey = PublicKeyCredential.parseRequestOptionsFromJSON(asObject(options) as unknown as PublicKeyCredentialRequestOptionsJSON);
    const credential = await navigator.credentials.get({ publicKey });
    if (!(credential instanceof PublicKeyCredential)) {
      throw new PasskeyCancelled();
    }
    return credential.toJSON();
  } catch (failure) {
    return rethrow(failure);
  }
}
