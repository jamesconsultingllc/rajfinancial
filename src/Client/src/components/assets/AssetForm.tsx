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
import { useNavigate } from "react-router-dom";
import { useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { Card } from "@/components/ui/card";
import { trySilentSignIn } from "@/auth/silent-sign-in";
import { useUnsavedChanges } from "@/hooks/use-unsaved-changes";
import { useCreateAsset, useUpdateAsset } from "@/services/asset-service";
import { ApiError } from "@/types/api";
import type { AssetDetailDto, AssetType, CreateAssetRequest } from "@/types/assets";
import { AssetField, type AssetFieldProps } from "./AssetField";
import { AssetFormSection } from "./AssetFormSection";
import { AssetPageHeader } from "./AssetPageHeader";
import { FormActionBar } from "./FormActionBar";
import { FormErrorSummary } from "./FormErrorSummary";
import { LeaveDialog } from "./LeaveDialog";
import { fieldId, FormLockContext, useMessage } from "./field-utils";
import {
  ASSET_TYPES, detailGroup, fieldsFor, isFieldShown, QUIET_PURCHASE_TYPES, TYPE_LAYOUT,
} from "./asset-form-layout";
import { describeSaveError, fromAsset, isRequired, removedDetailsType, toRequest } from "./asset-form-mapping";
import { createAssetFormSchema, type AssetFormValues } from "./asset-form-schema";
import { DEPRECIATION_TYPES } from "./type-specific-fields";

const DEPRECIATION_METHODS = ["None", "StraightLine", "DecliningBalance", "Macrs"];
const PURCHASE_FIELDS = ["purchasePrice", "purchaseDate", "marketValue", "lastValuationDate"] as const;

interface AssetFormProps {
  /** The stored asset when editing. */
  asset?: AssetDetailDto;
  initialType: AssetType;
  /** Field to focus instead of the heading. */
  initialFocus?: string;
  /** Menu beside the heading. Receives a way to leave without the warning. */
  headerActions?: (leave: () => void) => ReactNode;
  beneficiaries: ReactNode;
}

export function AssetForm({ asset, initialType, initialFocus, headerActions, beneficiaries }: AssetFormProps) {
  const { t } = useTranslation("assets");
  const message = useMessage();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const createAsset = useCreateAsset();
  const updateAsset = useUpdateAsset();

  // Values as first loaded, so that a background refetch does not overwrite typing.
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
  const [attempt, setAttempt] = useState(0);
  const summary = useRef<HTMLDivElement>(null);
  const [purchaseOpen, setPurchaseOpen] = useState<boolean>();
  const { blocker, allowNext } = useUnsavedChanges(isDirty);

  // Runs after the heading has taken focus.
  useEffect(() => {
    if (initialFocus) document.getElementById(fieldId(initialFocus))?.focus();
  }, [initialFocus]);

  // The summary can appear a render after the submit that asked for it.
  const focusedAttempt = useRef(0);
  useEffect(() => {
    if (attempt > focusedAttempt.current && summary.current) {
      focusedAttempt.current = attempt;
      summary.current.focus();
    }
  });

  async function save(request: CreateAssetRequest) {
    const run = () => asset
      ? updateAsset.mutateAsync({ id: asset.id, data: request })
      : createAsset.mutateAsync(request);
    try {
      return await run();
    } catch (error) {
      // An expired token gets one quiet renewal; a redirect would lose what was typed.
      if (error instanceof ApiError && error.status === 401 && (await trySilentSignIn())) return run();
      throw error;
    }
  }

  async function onValid(valid: AssetFormValues) {
    if (inFlight.current) return;
    inFlight.current = true;
    setSaving(true);
    setFailure(undefined);
    try {
      const saved = await save(toRequest(valid, asset));
      // Includes queries no page is showing, which would otherwise stay stale.
      await queryClient.invalidateQueries({ queryKey: ["assets"], refetchType: "all" });
      const focusAssetId = saved.id;
      allowNext();
      navigate("/assets", { state: { focusAssetId } });
      toast.success(t(asset ? "toast.updated" : "toast.added"), asset ? undefined : {
        action: {
          label: t("editor.assignBeneficiaries"),
          onClick: () => navigate("/assets", { state: { focusAssetId, assignAssetId: focusAssetId } }),
        },
      });
    } catch (error) {
      const problem = describeSaveError(error);
      if (problem.field && orderedPaths(valid).includes(problem.field)) {
        form.setError(problem.field as "name", { message: problem.messageKey });
      } else {
        setFailure(problem.field ? "errors.save.server" : problem.messageKey);
      }
      setAttempt((count) => count + 1);
    } finally {
      inFlight.current = false;
      setSaving(false);
    }
  }

  function changeType(next: string) {
    if (asset) return;
    allowNext();
    navigate(`/assets/new?type=${next}`, { replace: true });
  }

  const typeLayout = TYPE_LAYOUT[type];
  const fieldDefs = new Map(fieldsFor(type).map((field) => [field.name, field]));
  const shownTypeFields = (typeLayout ?? []).filter(([name]) => isFieldShown(type, name, values));
  const isShared = (name: string) => name === "institutionName" || name === "accountNumber";
  const typePath = (name: string) => (isShared(name) ? name : `details.${detailGroup(type)}.${name}`);
  const depreciable = DEPRECIATION_TYPES.includes(type);
  const depreciating = depreciable && values.depreciationMethod !== "None";

  const quiet = QUIET_PURCHASE_TYPES.includes(type);
  const purchaseHasValue = PURCHASE_FIELDS.some((name) => !!values[name]);
  const purchaseHasError = PURCHASE_FIELDS.some((name) => !!errors[name]);
  const showPurchase = !quiet || purchaseHasError || (purchaseOpen ?? purchaseHasValue);

  /** Every field on the page, top to bottom, for the error summary. */
  function orderedPaths(current: AssetFormValues): string[] {
    return [
      "type", "name", "currentValue",
      ...(TYPE_LAYOUT[current.type] ?? []).map(([name]) =>
        isShared(name) ? name : `details.${detailGroup(current.type)}.${name}`),
      ...PURCHASE_FIELDS,
      ...(DEPRECIATION_TYPES.includes(current.type)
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
    if (isShared(name)) return <AssetField key={name} path={name} width={width} />;
    const def = fieldDefs.get(name)!;
    const kind = def.money ? "money" : def.type;
    return (
      <AssetField
        key={typePath(name)}
        path={typePath(name)}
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
        <AssetPageHeader title={title} actions={headerActions?.(allowNext)} />

        {showSummary && (
          <FormErrorSummary
            ref={summary}
            title={invalid.length > 0 ? t("errors.summaryTitle", { count: invalid.length }) : t("errors.saveTitle")}
            message={failure && t(failure)}
            fields={invalid}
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

          <AssetFormSection title={t("editor.sections.beneficiaries")} grid={false}>
            {beneficiaries}
          </AssetFormSection>
        </Card>

        <div className="min-h-6 flex-1" />
        <FormActionBar
          dirty={isDirty}
          saving={saving}
          submitLabel={t(asset ? "editor.save" : "editor.add")}
        />
      </form>
      <LeaveDialog blocker={blocker} />
      </FormLockContext.Provider>
    </FormProvider>
  );
}
