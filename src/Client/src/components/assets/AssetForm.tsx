/**
 * The add and edit asset form, one page with a section for each group of
 * fields. Values are kept as the text the person typed; `asset-form-mapping`
 * turns them into a request.
 */
import { type ReactNode, useEffect, useRef, useState } from "react";
import { FormProvider, get, useForm, useWatch } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { useTranslation } from "react-i18next";
import { Helmet } from "react-helmet-async";
import { useLocation, useNavigate } from "react-router-dom";
import { toast } from "sonner";
import { Card } from "@/components/ui/card";
import { trySilentSignIn } from "@/auth/silent-sign-in";
import { useUnsavedChanges } from "@/hooks/use-unsaved-changes";
import { useCreateAsset, useUpdateAsset } from "@/services/asset-service";
import { ApiError } from "@/types/api";
import type { AssetDetailDto, AssetType, CreateAssetRequest, SensitiveName } from "@/types/assets";
import { AssetField, type AssetFieldProps } from "./AssetField";
import { listPath } from "./list-path";
import { AssetFormSection } from "./AssetFormSection";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";
import { OUTLINE_BUTTON } from "./styles";
import { BENEFICIARIES_AVAILABLE } from "./features";
import { AssetPageHeader } from "./AssetPageHeader";
import { FormActionBar } from "./FormActionBar";
import { FormErrorSummary } from "./FormErrorSummary";
import { LeaveDialog } from "./LeaveDialog";
import { SensitiveField } from "./SensitiveField";
import { fieldId, FormLockContext, useMessage } from "./field-utils";
import {
  ASSET_TYPES, fieldPath, fieldsFor, isFieldShown, QUIET_PURCHASE_TYPES, TYPE_LAYOUT,
} from "./asset-form-layout";
import { describeSaveError, fromAsset, isAssetStale, isRequired, removedDetailsType, toRequest } from "./asset-form-mapping";
import { createAssetFormSchema, type AssetFormValues } from "./asset-form-schema";
import { SENSITIVE_NAMES, showsDepreciation } from "./type-specific-fields";

const DEPRECIATION_METHODS = ["None", "StraightLine", "DecliningBalance", "Macrs"];
const PURCHASE_FIELDS = ["purchasePrice", "purchaseDate", "marketValue", "lastValuationDate"] as const;

interface AssetFormProps {
  /** The stored asset when editing. */
  asset?: AssetDetailDto;
  initialType: AssetType;
  /** Field to focus instead of the heading. */
  initialFocus?: string;
  /** Menu beside the heading. Receives a way to leave without the warning. */
  headerActions?: (leave: () => void, dirty: boolean) => ReactNode;
  /** Shown under the heading. */
  notice?: ReactNode;
  /** Left out, the section is not shown. */
  beneficiaries?: ReactNode;
  /** Replaces the form with the stored asset as it is now; false if it could not be read. */
  onLoadLatest?: () => Promise<boolean>;
}

export function AssetForm({ asset: latest, initialType, initialFocus, headerActions, notice, beneficiaries, onLoadLatest }: AssetFormProps) {
  const { t } = useTranslation("assets");
  const message = useMessage();
  const navigate = useNavigate();
  const { search } = useLocation();
  const createAsset = useCreateAsset();
  const updateAsset = useUpdateAsset();

  // The asset as first loaded, so that a background refetch neither overwrites typing
  // nor changes what "unchanged" means.
  const [asset] = useState(latest);
  const [defaults] = useState(() => fromAsset(asset, initialType));
  const form = useForm<AssetFormValues>({
    resolver: zodResolver(createAssetFormSchema(asset)) as never,
    defaultValues: defaults,
    shouldFocusError: false,
  });
  const { errors, isDirty } = form.formState;
  const values = useWatch({ control: form.control }) as AssetFormValues;
  const { type } = values;

  const [saving, setSaving] = useState(false);
  const inFlight = useRef(false);
  const [failure, setFailure] = useState<string>();
  // Saving again would send the same old version; only loading the latest helps.
  const [stale, setStale] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const summary = useRef<HTMLDivElement>(null);
  const [purchaseOpen, setPurchaseOpen] = useState<boolean>();
  const [unsure, setUnsure] = useState(false);
  const { blocker, allowNext } = useUnsavedChanges(isDirty);

  // A save can finish after the person has gone, or while they are being asked about going.
  const here = useRef(true);
  const leaving = useRef(blocker);
  leaving.current = blocker;
  useEffect(() => {
    here.current = true;
    return () => { here.current = false; };
  }, []);

  // Runs after the heading has taken focus.
  useEffect(() => {
    if (initialFocus) document.getElementById(fieldId(initialFocus))?.focus();
  }, [initialFocus]);

  // The summary can appear a render after the submit that asked for it.
  const focusedAttempt = useRef(0);
  // A failure that arrived behind the leave question, where focus cannot reach it.
  const unseen = useRef(false);
  useEffect(() => {
    if (attempt > focusedAttempt.current && summary.current) {
      focusedAttempt.current = attempt;
      unseen.current = blocker.state === "blocked";
      if (!unseen.current) summary.current.focus();
    }
  });
  const takeUnseenFailure = () => {
    const element = unseen.current ? summary.current : null;
    unseen.current = false;
    return element;
  };

  async function save(request: CreateAssetRequest) {
    const run = () => asset
      ? updateAsset.mutateAsync({ id: asset.id, data: request, version: asset.version })
      : createAsset.mutateAsync(request);
    try {
      return await run();
    } catch (error) {
      // An expired token gets one quiet renewal; a redirect would lose what was typed.
      // Not once they have left: they were told their changes would be lost.
      if (error instanceof ApiError && error.status === 401 && here.current && (await trySilentSignIn())
        && here.current) return run();
      throw error;
    }
  }

  async function onValid(valid: AssetFormValues) {
    if (inFlight.current) return;
    inFlight.current = true;
    setSaving(true);
    setFailure(undefined);
    setStale(false);
    setUnsure(false);
    try {
      const saved = await save(toRequest(valid, asset));
      const focusAssetId = saved.id;
      // Where they asked to go, if they did; nowhere, if they are already gone.
      if (here.current) {
        if (leaving.current.state === "blocked") leaving.current.proceed();
        else {
          allowNext();
          navigate(listPath(search), { state: { focusAssetId } });
        }
      }
      toast.success(t(asset ? "toast.updated" : "toast.added"), asset ? undefined : {
        action: BENEFICIARIES_AVAILABLE ? {
          label: t("editor.assignBeneficiaries"),
          onClick: () => navigate(listPath(search), { state: { focusAssetId, assignAssetId: focusAssetId } }),
        } : undefined,
      });
    } catch (error) {
      if (!here.current) {
        const failed = isAssetStale(error) ? "errors.save.staleLeft" : describeSaveError(error, valid, !asset).failure;
        toast.error(message(failed ?? "errors.save.server"));
        return;
      }
      if (isAssetStale(error)) {
        setStale(true);
        setFailure("errors.save.stale");
        setAttempt((count) => count + 1);
        return;
      }
      const problem = describeSaveError(error, valid, !asset);
      const onPage = orderedPaths(valid);
      const hidden: string[] = [];
      for (const { path, message: text } of problem.fields) {
        if (onPage.includes(path)) form.setError(path as "name", { message: text });
        else hidden.push(message(text));
      }
      setFailure(hidden.length ? `errors.save.invalid|${hidden.join(" ")}` : problem.failure);
      setUnsure(!!problem.unsure);
      setAttempt((count) => count + 1);
    } finally {
      inFlight.current = false;
      setSaving(false);
    }
  }

  const [loadingLatest, setLoadingLatest] = useState(false);
  async function loadLatest() {
    if (loadingLatest || !onLoadLatest) return;
    setLoadingLatest(true);
    // On success this form is replaced, so there is nothing more to set.
    if (await onLoadLatest()) return;
    setLoadingLatest(false);
    setFailure("errors.save.reloadFailed");
    setAttempt((count) => count + 1);
  }

  function changeType(next: string) {
    if (asset) return;
    allowNext();
    navigate(`/assets/new?type=${next}`, { replace: true });
  }

  const typeLayout = TYPE_LAYOUT[type];
  const fieldDefs = new Map(fieldsFor(type).map((field) => [field.name, field]));
  const shownTypeFields = (typeLayout ?? []).filter(([name]) => isFieldShown(type, name, values));
  const depreciable = showsDepreciation(type, asset);
  const depreciating = depreciable && values.depreciationMethod !== "None";

  const quiet = QUIET_PURCHASE_TYPES.includes(type);
  const purchaseHasValue = PURCHASE_FIELDS.some((name) => !!values[name]);
  const purchaseHasError = PURCHASE_FIELDS.some((name) => !!errors[name]);
  const showPurchase = !quiet || purchaseHasError || (purchaseOpen ?? purchaseHasValue);

  /** Every field on the page, top to bottom, for the error summary. */
  function orderedPaths(current: AssetFormValues): string[] {
    return [
      "type", "name", "currentValue",
      ...(TYPE_LAYOUT[current.type] ?? []).map(([name]) => fieldPath(current.type, name)),
      ...PURCHASE_FIELDS,
      ...(showsDepreciation(current.type, asset)
        ? ["depreciationMethod", "usefulLifeMonths", "salvageValue", "inServiceDate"] : []),
      "description",
    ];
  }

  const invalid = orderedPaths(values).flatMap((path) => {
    const error = get(errors, path) as { message?: string } | undefined;
    return error?.message ? [{ id: fieldId(path), message: message(error.message) }] : [];
  });
  const showSummary = invalid.length > 0 || !!failure;

  const title = asset
    ? t("editor.editTitle", { name: asset.name })
    : t(`editor.addTitle.${type}`);
  const pageTitle = showSummary ? t("page.errorTitle", { title }) : title;

  const removed = removedDetailsType(values, asset);
  const typeNote = removed && t("editor.removes", { details: t(`types.${removed}`).toLowerCase() });

  function typeField([name, width]: [string, AssetFieldProps["width"]]) {
    if (name === "institutionName") return <AssetField key={name} path={name} width={width} />;
    if ((SENSITIVE_NAMES as string[]).includes(name)) {
      const field = name as SensitiveName;
      // For a policy, the account number is the policy number.
      const policy = type === "Insurance" && field === "accountNumber";
      return (
        <SensitiveField
          key={`${type}-${field}`}
          field={field}
          name={policy ? "policyNumber" : field}
          width={width}
          required={policy && asset?.type !== "Insurance"}
          helpKey={field === "accountNumber" ? undefined : `help.${type}.${field}`}
          stored={asset?.sensitive?.[field]}
        />
      );
    }
    const def = fieldDefs.get(name)!;
    const kind = def.money ? "money" : def.type;
    return (
      <AssetField
        key={fieldPath(type, name)}
        path={fieldPath(type, name)}
        width={width}
        kind={kind}
        required={isRequired(type, def, asset)}
        helpKey={def.helpKey}
        unit={def.unit}
        grouped={def.grouped}
        options={def.options?.map((option) => ({ value: option.value, label: t(option.labelKey) }))}
      />
    );
  }

  return (
    <FormProvider {...form}>
      <FormLockContext.Provider value={saving}>
      <Helmet>
        <title>{t("page.editorTitle", { title: pageTitle })}</title>
      </Helmet>
      <form
        noValidate
        className="mx-auto flex w-full max-w-[1200px] flex-1 flex-col"
        onSubmit={form.handleSubmit(onValid, () => {
          setFailure(undefined);
          setAttempt((count) => count + 1);
        })}
      >
        <AssetPageHeader title={title} actions={headerActions?.(allowNext, isDirty)} />
        {notice}

        {showSummary && (
          <FormErrorSummary
            ref={summary}
            title={invalid.length > 0
              ? t("errors.summaryTitle", { count: invalid.length })
              : t(stale ? "errors.staleTitle" : unsure ? "errors.unsureTitle" : "errors.saveTitle")}
            message={failure && message(failure)}
            fields={invalid}
            action={stale && (
              <Button type="button" variant="outline" className={cn("mt-3", OUTLINE_BUTTON, "aria-disabled:opacity-50")}
                aria-disabled={loadingLatest || undefined} onClick={loadLatest}>
                {t("errors.loadLatest")}
              </Button>
            )}
          />
        )}

        <p className="mt-3 text-sm text-foreground">{t("editor.required")}</p>

        <Card className="mt-3 border-border">
          <AssetFormSection title={t("editor.sections.basics")}>
            <AssetField
              path="type"
              width={4}
              kind="select"
              required
              note={typeNote}
              onSelected={changeType}
              options={ASSET_TYPES.map((value) => ({ value, label: t(`types.${value}`) }))}
            />
            <AssetField path="name" width={5} required />
            <AssetField path="currentValue" width={3} kind="money" required helpKey="help.common.currentValue" />
          </AssetFormSection>

          {typeLayout && (
            <AssetFormSection title={t(`editor.typeSections.${type}`)}>
              {shownTypeFields.map(typeField)}
            </AssetFormSection>
          )}

          <AssetFormSection
            title={t("editor.sections.purchase")}
            disclosure={quiet ? { open: showPurchase, onToggle: () => setPurchaseOpen(!showPurchase) } : undefined}
          >
            <AssetField path="purchasePrice" width={3} kind="money" helpKey="help.common.purchasePrice" />
            <AssetField path="purchaseDate" width={3} kind="date" />
            <AssetField path="marketValue" width={3} kind="money" helpKey="help.common.marketValue" />
            <AssetField path="lastValuationDate" width={3} kind="date" />
          </AssetFormSection>

          {depreciable && (
            <AssetFormSection
              title={t("editor.sections.depreciation")}
              note={type === "RealEstate" ? t("editor.depreciationNote") : undefined}
            >
              <AssetField
                path="depreciationMethod"
                width={6}
                kind="select"
                helpKey="help.common.depreciationMethod"
                options={DEPRECIATION_METHODS.map((value) => ({ value, label: t(`options.DepreciationMethod.${value}`) }))}
              />
              {depreciating && (
                <>
                  <div className="hidden lg:col-span-6 lg:block" />
                  <AssetField path="usefulLifeMonths" width={4} kind="number" required unit="months" helpKey="help.common.usefulLifeMonths" />
                  <AssetField path="salvageValue" width={4} kind="money" helpKey="help.common.salvageValue" />
                  <AssetField path="inServiceDate" width={4} kind="date" helpKey="help.common.inServiceDate" />
                </>
              )}
            </AssetFormSection>
          )}

          <AssetFormSection title={t("editor.sections.notes")}>
            <AssetField path="description" width={12} kind="textarea" />
          </AssetFormSection>

          {beneficiaries && (
            <AssetFormSection title={t("editor.sections.beneficiaries")} grid={false}>
              {beneficiaries}
            </AssetFormSection>
          )}
        </Card>

        <div className="min-h-6 flex-1" />
        <FormActionBar
          dirty={isDirty}
          saving={saving}
          submitLabel={t(asset ? "editor.save" : "editor.add")}
        />
      </form>
      <LeaveDialog blocker={blocker} focusOnStay={takeUnseenFailure} />
      </FormLockContext.Provider>
    </FormProvider>
  );
}
