/** The pages for adding an asset (choose a type, then fill in the form) and editing one (AB#1299). */
import { Helmet } from "react-helmet-async";
import { useTranslation } from "react-i18next";
import { useLocation, useParams, useSearchParams } from "react-router-dom";
import { DashboardLayout } from "@/components/dashboard/DashboardLayout";
import { AssetForm } from "@/components/assets/AssetForm";
import { BENEFICIARIES_AVAILABLE } from "@/components/assets/features";
import { AssetPageHeader } from "@/components/assets/AssetPageHeader";
import { AssetTypeLinks } from "@/components/assets/AssetTypeLinks";
import { EditAsset } from "@/components/assets/EditAsset";
import { isAssetType } from "@/components/assets/asset-form-layout";

export default function AssetEditor() {
  const { id } = useParams();
  const [params] = useSearchParams();
  const { state } = useLocation();
  const type = params.get("type");

  return (
    <DashboardLayout fill>
      {id
        ? <EditAsset key={id} id={id} initialFocus={(state as { focusField?: string } | null)?.focusField} />
        : isAssetType(type) ? <NewAsset type={type} /> : <ChooseType />}
    </DashboardLayout>
  );
}

function ChooseType() {
  const { t } = useTranslation("assets");
  return (
    <>
      <Helmet>
        <title>{t("page.editorTitle", { title: t("editor.chooseTitle") })}</title>
      </Helmet>
      <div className="mx-auto w-full max-w-[1200px] pb-6">
        <AssetPageHeader title={t("editor.chooseTitle")} />
        <h2 id="asset-kind" className="mt-6 text-base font-bold text-foreground">{t("editor.chooseHeading")}</h2>
        <AssetTypeLinks labelledBy="asset-kind" />
      </div>
    </>
  );
}

function NewAsset({ type }: { type: Parameters<typeof AssetForm>[0]["initialType"] }) {
  const { t } = useTranslation("assets");
  return (
    <AssetForm
      initialType={type}
      beneficiaries={BENEFICIARIES_AVAILABLE
        ? <p className="text-sm leading-6 text-foreground">{t("editor.beneficiariesLater")}</p>
        : undefined}
    />
  );
}
