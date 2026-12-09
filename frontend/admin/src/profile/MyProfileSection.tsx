import { useEffect, useState } from "react";
import { getMyProfile, putMyProfile, type ProfileField, type ProfileValues } from "./api";
import { ProfileForm } from "./ProfileForm";

/** The profile fields the signed-in user may edit. Hidden when there are none. */
export function MyProfileSection() {
  const [fields, setFields] = useState<ProfileField[]>([]);
  const [values, setValues] = useState<ProfileValues>({});

  useEffect(() => {
    let cancelled = false;
    getMyProfile()
      .then((profile) => {
        if (!cancelled) {
          setFields([...profile.fields].sort((a, b) => a.order - b.order));
          setValues(profile.values);
        }
      })
      .catch(() => !cancelled && setFields([]));
    return () => {
      cancelled = true;
    };
  }, []);

  if (fields.length === 0) {
    return null;
  }

  return (
    <ProfileForm
      title="Profile details"
      fields={fields}
      values={values}
      isEditable={() => true}
      onSave={async (changed) => {
        const updated = await putMyProfile(changed);
        setFields([...updated.fields].sort((a, b) => a.order - b.order));
        setValues(updated.values);
        return updated.values;
      }}
    />
  );
}
