import { useEffect, useState } from "react";
import { useCan } from "../../auth/AuthContext";
import { getUserProfile, listProfileFields, putUserProfile, type ProfileField, type ProfileValues } from "../../profile/api";
import { ProfileForm } from "../../profile/ProfileForm";

/** The declared profile fields of one user. Hidden when no fields are declared or they cannot be loaded. */
export function UserProfileSection({ userId }: { userId: string }) {
  const canWrite = useCan("users.write");
  const [fields, setFields] = useState<ProfileField[] | null>(null);
  const [values, setValues] = useState<ProfileValues>({});

  useEffect(() => {
    let cancelled = false;
    Promise.all([listProfileFields(), getUserProfile(userId)])
      .then(([loadedFields, profile]) => {
        if (!cancelled) {
          setFields([...loadedFields].sort((a, b) => a.order - b.order));
          setValues(profile.values);
        }
      })
      .catch(() => !cancelled && setFields([]));
    return () => {
      cancelled = true;
    };
  }, [userId]);

  if (!fields || fields.length === 0) {
    return null;
  }

  return (
    <ProfileForm
      title="Profile"
      fields={fields}
      values={values}
      isEditable={(field) => canWrite && field.editableBy.includes("admin")}
      onSave={async (changed) => {
        const updated = await putUserProfile(userId, changed);
        setValues(updated.values);
        return updated.values;
      }}
    />
  );
}
