/** The edit page: loading, not found and failed states, then the form with its menu. */
import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Helmet } from "react-helmet-async";
import { Link, useLocation, useNavigate } from "react-router-dom";
import { useQueryClient } from "@tanstack/react-query";
import { Archive, ArchiveRestore, MoreHorizontal, Trash2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { cn } from "@/lib/utils";
import { useAsset } from "@/services/asset-service";
import type { AssetDetailDto } from "@/types/assets";
import { AssetForm } from "./AssetForm";
import { listPath } from "./list-path";
import { BeneficiaryAssignmentDialog } from "./BeneficiaryAssignmentDialog";
import { DeleteAssetDialog } from "./DeleteAssetDialog";
import { DisposalNotice } from "./DisposalNotice";
import { DisposeAssetDialog } from "./DisposeAssetDialog";
import { RestoreAssetDialog } from "./RestoreAssetDialog";
import { isAssetNotFound } from "./asset-form-mapping";
import { BENEFICIARIES_AVAILABLE } from "./features";
import { FOCUS, MENU_ITEM, OUTLINE_BUTTON } from "./styles";

export function EditAsset({ id, initialFocus }: { id: string; initialFocus?: string }) {
  const { data: asset, error, refetch } = useAsset(id);

  // A stored asset stays on screen if a later refetch fails, so typing is not lost.
  if (asset && !isAssetNotFound(error)) {
    return <LoadedAsset asset={asset} initialFocus={initialFocus} refetch={refetch} />;
  }
  if (!error) return <Loading />;
  return <Unavailable notFound={isAssetNotFound(error)} onRetry={() => refetch()} />;
}

function Loading() {
  const { t } = useTranslation("assets");
  return (
    <div className="mx-auto w-full max-w-[1200px]">
      <p role="status" className="sr-only">{t("editor.loading")}</p>
      <div aria-hidden="true">
        <Skeleton className="h-5 w-20" />
        <Skeleton className="mt-2 h-8 w-64 max-w-full" />
        <Card className="mt-6 space-y-6 border-border p-4 md:p-6">
          {[1, 2, 3].map((section) => (
            <div key={section} className="space-y-3">
              <Skeleton className="h-5 w-32" />
              <Skeleton className="h-10 w-full" />
            </div>
          ))}
        </Card>
      </div>
    </div>
  );
}

function Unavailable({ notFound, onRetry }: { notFound: boolean; onRetry: () => void }) {
  const { search } = useLocation();
  const { t } = useTranslation("assets");
  const heading = useRef<HTMLHeadingElement>(null);
  const title = t(notFound ? "editor.notFound" : "editor.loadFailed");

  useEffect(() => {
    heading.current?.focus();
  }, []);

  return (
    <div className="mx-auto flex w-full max-w-[1200px] flex-col items-center gap-4 py-16 text-center">
      <Helmet>
        <title>{t("page.editorTitle", { title })}</title>
      </Helmet>
      <h1 ref={heading} tabIndex={-1} className="text-2xl font-bold text-foreground focus:outline-none">{title}</h1>
      {notFound && <p className="text-sm text-foreground">{t("editor.notFoundDescription")}</p>}
      {!notFound && (
        <Button type="button" variant="outline" className={OUTLINE_BUTTON} onClick={onRetry}>
          {t("editor.retry")}
        </Button>
      )}
      <Button asChild variant="link" className={cn("text-foreground underline", FOCUS)}>
        <Link to={listPath(search)}>{t("editor.back")}</Link>
      </Button>
    </div>
  );
}

function LoadedAsset({ asset, initialFocus, refetch }: {
  asset: AssetDetailDto;
  initialFocus?: string;
  refetch: () => Promise<{ data?: AssetDetailDto; isError: boolean }>;
}) {
  const { t } = useTranslation("assets");
  const navigate = useNavigate();
  const { search } = useLocation();
  const queryClient = useQueryClient();
  const [confirmingDelete, setConfirmingDelete] = useState(false);
  const [disposal, setDisposal] = useState<"dispose" | "restore">();
  const unsaved = useRef(false);
  const [managing, setManaging] = useState(false);
  const leave = useRef<() => void>();
  const menuButton = useRef<HTMLButtonElement>(null);
  const manageButton = useRef<HTMLButtonElement>(null);
  const wasManaging = useRef(false);
  // What the form and its delete work from: the asset as opened, until the person asks for the latest.
  const [opened, setOpened] = useState({ asset, generation: 0 });

  async function loadLatest() {
    const result = await refetch();
    if (result.isError || !result.data) return false;
    setOpened(({ generation }) => ({ asset: result.data!, generation: generation + 1 }));
    return true;
  }

  // After a change of its own the server has answered with the asset; nothing is read again.
  const showSaved = (saved: AssetDetailDto) =>
    setOpened(({ generation }) => ({ asset: saved, generation: generation + 1 }));

  // The beneficiary dialog has no trigger of its own to hand focus back to.
  useEffect(() => {
    if (wasManaging.current && !managing) manageButton.current?.focus();
    wasManaging.current = managing;
  }, [managing]);

  return (
    <>
      <AssetForm
        key={opened.generation}
        asset={opened.asset}
        initialType={opened.asset.type}
        initialFocus={opened.generation ? undefined : initialFocus}
        onLoadLatest={loadLatest}
        notice={opened.asset.isDisposed && <DisposalNotice asset={opened.asset} />}
        headerActions={(allowLeave, dirty) => {
          leave.current = allowLeave;
          unsaved.current = dirty;
          return (
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <Button ref={menuButton} type="button" variant="ghost" size="icon" className={cn("hover:text-foreground", FOCUS)}
                  aria-label={t("actions.moreActionsFor", { name: opened.asset.name })}>
                  <MoreHorizontal aria-hidden="true" />
                </Button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align="end">
                {opened.asset.isDisposed ? (
                  <DropdownMenuItem className={MENU_ITEM} onSelect={() => setDisposal("restore")}>
                    <ArchiveRestore className="mr-2 h-4 w-4" aria-hidden="true" /> {t("actions.restore")}
                  </DropdownMenuItem>
                ) : (
                  <DropdownMenuItem className={MENU_ITEM} onSelect={() => setDisposal("dispose")}>
                    <Archive className="mr-2 h-4 w-4" aria-hidden="true" /> {t("actions.dispose")}
                  </DropdownMenuItem>
                )}
                <DropdownMenuItem className={cn("text-destructive dark:text-red-400", MENU_ITEM)} onSelect={() => setConfirmingDelete(true)}>
                  <Trash2 className="mr-2 h-4 w-4" aria-hidden="true" /> {t("actions.delete")}
                </DropdownMenuItem>
              </DropdownMenuContent>
            </DropdownMenu>
          );
        }}
        beneficiaries={BENEFICIARIES_AVAILABLE ? (
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="text-sm text-foreground">
              <p className="font-medium">
                {t(asset.hasBeneficiaries ? "editor.beneficiariesAssigned" : "editor.beneficiariesNone")}
              </p>
              <p className="mt-1">{t("editor.beneficiariesNote")}</p>
            </div>
            <Button ref={manageButton} type="button" variant="outline" className={OUTLINE_BUTTON} onClick={() => setManaging(true)}>
              {t("editor.manageBeneficiaries")}
            </Button>
          </div>
        ) : undefined}
      />
      <DeleteAssetDialog
        asset={confirmingDelete ? opened.asset : null}
        onLoadLatest={loadLatest}
        onClose={() => setConfirmingDelete(false)}
        returnFocusTo={menuButton}
        onDeleted={() => {
          leave.current?.();
          navigate(listPath(search), { state: { focusAssetId: asset.id } });
          queryClient.removeQueries({ queryKey: ["assets", asset.id] });
        }}
      />
      <DisposeAssetDialog
        asset={disposal === "dispose" ? opened.asset : null}
        unsaved={unsaved.current}
        onClose={() => setDisposal(undefined)}
        onDisposed={showSaved}
        onLoadLatest={loadLatest}
        returnFocusTo={menuButton}
      />
      <RestoreAssetDialog
        asset={disposal === "restore" ? opened.asset : null}
        unsaved={unsaved.current}
        onClose={() => setDisposal(undefined)}
        onRestored={showSaved}
        onLoadLatest={loadLatest}
        returnFocusTo={menuButton}
      />
      {managing && (
        <BeneficiaryAssignmentDialog open onOpenChange={setManaging} asset={asset} />
      )}
    </>
  );
}
