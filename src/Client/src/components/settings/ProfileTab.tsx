import { useState, useEffect, useRef, type Ref } from "react";
import { useTranslation } from "react-i18next";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Avatar, AvatarFallback, AvatarImage } from "@/components/ui/avatar";
import { Separator } from "@/components/ui/separator";
import { Skeleton } from "@/components/ui/skeleton";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Camera, Lock, Calendar, CircleAlert } from "lucide-react";
import { toast } from "sonner";
import { useAuth } from "@/auth/useAuth";
import { useAuthProfile } from "@/hooks/use-auth-profile";
import { useUpdateProfile, type UpdateProfileInput } from "@/hooks/use-update-profile";
import { ApiError } from "@/types/api";

const LOCALES = [
  { value: "en-US", label: "English (US)" },
  { value: "es-MX", label: "Español (MX)" },
  { value: "es-ES", label: "Español (ES)" },
  { value: "fr-FR", label: "Français (FR)" },
  { value: "pt-BR", label: "Português (BR)" },
];

const TIMEZONES = [
  "America/New_York", "America/Chicago", "America/Denver", "America/Los_Angeles",
  "America/Anchorage", "Pacific/Honolulu", "Europe/London", "Europe/Paris", "Asia/Tokyo",
];

const CURRENCIES = ["USD", "EUR", "GBP", "MXN", "BRL", "CAD"];

function ProfileLoading() {
  const { t } = useTranslation("settings");

  return (
    <div className="space-y-6" aria-busy="true">
      <Card className="bg-card border-border/50">
        <CardContent className="p-6">
          <div className="flex flex-wrap items-center gap-6">
            <Skeleton className="w-20 h-20 rounded-full" />
            <div className="space-y-2">
              <Skeleton className="h-6 w-40" />
              <Skeleton className="h-4 w-48" />
            </div>
          </div>
        </CardContent>
      </Card>
      <Card className="bg-card border-border/50">
        <CardHeader>
          <Skeleton className="h-6 w-32" />
        </CardHeader>
        <CardContent className="space-y-4">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
          <div className="flex justify-end">
            <Button variant="gold" disabled>
              {t("profile.saveChanges")}
            </Button>
          </div>
        </CardContent>
      </Card>
    </div>
  );
}

function ProfileLoadFailed({ isRetrying, onRetry }: Readonly<{ isRetrying: boolean; onRetry: () => void }>) {
  const { t } = useTranslation("settings");

  return (
    <Card className="bg-card border-border/50">
      <CardContent className="p-6 space-y-4">
        {/* Removed while retrying, so that a second failure is announced again.
            Not the destructive variant: its red text is below 4.5:1 on the dark card. */}
        {!isRetrying && (
          <Alert className="border-destructive">
            <CircleAlert className="h-4 w-4" aria-hidden="true" />
            <AlertDescription>{t("profile.loadError")}</AlertDescription>
          </Alert>
        )}
        {/* aria-disabled, not disabled: the button keeps keyboard focus while retrying. */}
        <Button
          variant="outline"
          aria-disabled={isRetrying}
          className="aria-disabled:cursor-progress"
          onClick={() => {
            if (!isRetrying) onRetry();
          }}
        >
          {isRetrying ? t("profile.retrying") : t("profile.retry")}
        </Button>
      </CardContent>
    </Card>
  );
}

type Field = keyof UpdateProfileInput;

/** Drops the edits a save has stored, keeping anything typed since it was sent. */
function unsavedEdits(edits: UpdateProfileInput, stored: UpdateProfileInput): UpdateProfileInput {
  return Object.fromEntries(
    Object.entries(edits).filter(([field, value]) => stored[field as Field] !== value),
  );
}

function saveErrorKey(error: Error) {
  const status = error instanceof ApiError ? error.status : undefined;
  if (status === 401) return "profile.saveUnauthorized";
  if (status === 403) return "profile.saveForbidden";
  return "profile.saveError";
}

interface ProfileFormProps {
  profile: NonNullable<ReturnType<typeof useAuthProfile>["profile"]>;
  updatedAt: number;
  nameInput: Ref<HTMLInputElement>;
  isSaving: boolean;
  saveError: Error | null;
  onSave: (changes: UpdateProfileInput, onSaved: () => void) => void;
}

/** Rendered only once the saved values have loaded, so there are no defaults to save. */
function ProfileForm({
  profile,
  updatedAt,
  nameInput,
  isSaving,
  saveError,
  onSave,
}: Readonly<ProfileFormProps>) {
  const { t } = useTranslation("settings");
  const { user } = useAuth();

  // Only the fields the user has changed: these are all that a save sends, so it cannot
  // write back a value that has changed since the form loaded. Others show the saved value.
  const [edits, setEdits] = useState<UpdateProfileInput>({});
  const saved: Required<UpdateProfileInput> = {
    displayName: profile.displayName,
    locale: profile.locale,
    timezone: profile.timezone,
    currency: profile.currency,
  };
  const values = { ...saved, ...edits };

  // Fields sent by a save whose outcome is not known: it is in flight, or it failed, and the
  // server may have stored it and lost the reply. They stay edits even at the saved value.
  const [unsettled, setUnsettled] = useState<UpdateProfileInput>({});
  // A later fetch shows what the server holds, which settles them.
  const [seenAt, setSeenAt] = useState(updatedAt);
  if (seenAt !== updatedAt) {
    setSeenAt(updatedAt);
    if (!isSaving) {
      setUnsettled({});
      setEdits((current) => unsavedEdits(current, saved));
    }
  }
  const edit = (field: Field) => (value: string) =>
    setEdits((current) => {
      const next = { ...current, [field]: value };
      // Put back to the saved value: nothing to send, unless that value is in doubt.
      if (value === saved[field] && unsettled[field] === undefined) delete next[field];
      return next;
    });

  const handleSave = () => {
    if (isSaving) return;
    const submitted = edits;
    setUnsettled((current) => ({ ...current, ...submitted }));
    onSave(submitted, () => {
      setUnsettled({});
      setEdits((current) => unsavedEdits(current, submitted));
    });
  };

  const displayName = profile.displayName || user?.name || "User";
  const email = user?.email ?? "";
  const initials = user?.initials ?? displayName.split(" ").map(n => n[0]).join("").slice(0, 2);

  // Format member since date from profile createdAt
  const memberSince = profile.createdAt
    ? new Date(profile.createdAt.value).toLocaleDateString("en-US", {
        month: "long",
        year: "numeric",
      })
    : null;

  return (
    <div className="space-y-6">
      <Card className="bg-card border-border/50">
        <CardContent className="p-6">
          <div className="flex flex-wrap items-center gap-6">
            <div className="relative">
              <Avatar className="w-20 h-20">
                <AvatarImage />
                <AvatarFallback className="bg-primary/20 text-primary text-xl font-semibold">
                  {initials}
                </AvatarFallback>
              </Avatar>
              <button
                aria-label={t("profile.uploadAvatar")}
                className="absolute -bottom-1 -right-1 w-9 h-9 rounded-full bg-primary text-primary-foreground flex items-center justify-center hover:bg-primary/90 transition-colors"
              >
                <Camera className="w-4 h-4" aria-hidden="true" />
              </button>
            </div>
            <div className="min-w-0 [overflow-wrap:anywhere]">
              <h2 className="text-lg font-semibold text-foreground">{displayName}</h2>
              <div className="flex items-center gap-1.5 text-sm text-muted-foreground">
                <Lock className="w-3.5 h-3.5 shrink-0" />
                <span className="min-w-0">{email}</span>
              </div>
              {memberSince && (
                <div className="flex items-center gap-1 mt-1 text-xs text-muted-foreground">
                  <Calendar className="w-3 h-3" />
                  <span>{t("profile.memberSince", { date: memberSince })}</span>
                </div>
              )}
            </div>
          </div>
        </CardContent>
      </Card>

      <Card className="bg-card border-border/50">
        <CardHeader>
          <CardTitle className="text-lg">{t("profile.personalInfo")}</CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="space-y-2">
            <Label htmlFor="displayName">{t("profile.displayName")}</Label>
            <Input ref={nameInput} id="displayName" value={values.displayName} onChange={e => edit("displayName")(e.target.value)} maxLength={200} />
          </div>

          <Separator />
          <h3 className="text-sm font-semibold text-foreground">{t("profile.preferences")}</h3>

          <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
            <div className="space-y-2">
              <Label htmlFor="profile-locale">{t("profile.locale")}</Label>
              <Select value={values.locale} onValueChange={edit("locale")}>
                <SelectTrigger id="profile-locale"><SelectValue /></SelectTrigger>
                <SelectContent>
                  {LOCALES.map(l => (
                    <SelectItem key={l.value} value={l.value}>{l.label}</SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
            <div className="space-y-2">
              <Label htmlFor="profile-timezone">{t("profile.timezone")}</Label>
              <Select value={values.timezone} onValueChange={edit("timezone")}>
                <SelectTrigger id="profile-timezone"><SelectValue /></SelectTrigger>
                <SelectContent>
                  {TIMEZONES.map(tz => (
                    <SelectItem key={tz} value={tz}>{tz.replace(/_/g, " ")}</SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
            <div className="space-y-2">
              <Label htmlFor="profile-currency">{t("profile.currency")}</Label>
              <Select value={values.currency} onValueChange={edit("currency")}>
                <SelectTrigger id="profile-currency"><SelectValue /></SelectTrigger>
                <SelectContent>
                  {CURRENCIES.map(c => (
                    <SelectItem key={c} value={c}>{c}</SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
          </div>

          <Separator />
          {/* Gone while saving, so that a second failure is announced again. */}
          {saveError && (
            <Alert className="border-destructive">
              <CircleAlert className="h-4 w-4" aria-hidden="true" />
              <AlertDescription>{t(saveErrorKey(saveError))}</AlertDescription>
            </Alert>
          )}
          <div className="flex justify-end">
            <Button variant="gold" onClick={handleSave} aria-disabled={isSaving} className="aria-disabled:cursor-progress">
              {isSaving ? t("profile.saving") : t("profile.saveChanges")}
            </Button>
          </div>
        </CardContent>
      </Card>
    </div>
  );
}

export function ProfileTab() {
  const { t } = useTranslation("settings");
  const { profile, updatedAt, loadFailed, isFetching, refetch } = useAuthProfile();
  const { mutate: updateProfile, isPending, error: saveError } = useUpdateProfile();

  // Update an existing live region rather than inserting one already populated.
  const [mounted, setMounted] = useState(false);
  useEffect(() => setMounted(true), []);

  // The retry button goes away once the profile arrives, so hand its focus to the form.
  const nameInput = useRef<HTMLInputElement>(null);
  const retried = useRef(false);
  useEffect(() => {
    if (profile && retried.current) {
      retried.current = false;
      if (document.activeElement === document.body) nameInput.current?.focus();
    }
  }, [profile]);

  const retry = () => {
    retried.current = true;
    refetch();
  };

  const save = (changes: UpdateProfileInput, onSaved: () => void) =>
    updateProfile(changes, {
      onSuccess: () => {
        onSaved();
        toast.success(t("profile.saved"));
      },
    });

  let status = "";
  if (!profile && (!loadFailed || isFetching)) status = t("profile.loading");
  else if (isPending) status = t("profile.saving");

  let content;
  if (profile) {
    content = (
      <ProfileForm
        profile={profile}
        updatedAt={updatedAt}
        nameInput={nameInput}
        isSaving={isPending}
        saveError={saveError}
        onSave={save}
      />
    );
  } else if (loadFailed) {
    content = <ProfileLoadFailed isRetrying={isFetching} onRetry={retry} />;
  } else {
    content = <ProfileLoading />;
  }

  return (
    <div>
      <p role="status" aria-live="polite" className="sr-only">{mounted ? status : ""}</p>
      {content}
    </div>
  );
}
