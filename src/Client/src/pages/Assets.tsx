import { useState, useEffect, useRef } from "react";
import { useTranslation } from "react-i18next";
import { Link, useLocation, useNavigate, useSearchParams } from "react-router-dom";
import { type InfiniteData, useQueryClient } from "@tanstack/react-query";
import { Helmet } from "react-helmet-async";
import { DashboardLayout } from "@/components/dashboard/DashboardLayout";
import { Card, CardContent } from "@/components/ui/card";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { Skeleton } from "@/components/ui/skeleton";
import {
  Table, TableHeader, TableHead, TableBody, TableRow, TableCell,
} from "@/components/ui/table";
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger, DropdownMenuSeparator,
} from "@/components/ui/dropdown-menu";
import {
  Plus, MoreHorizontal, ChevronRight, AlertTriangle, Package,
  Pencil, DollarSign, Users, Trash2, CheckCircle2,
  LayoutGrid, List, Archive, ArchiveRestore,
} from "lucide-react";
import { cn } from "@/lib/utils";
import { forgetFailedLists, getAsset, useAssets, useAssetSummary } from "@/services/asset-service";
import { DisposeAssetDialog } from "@/components/assets/DisposeAssetDialog";
import { RestoreAssetDialog } from "@/components/assets/RestoreAssetDialog";
import { DisposedBadge } from "@/components/assets/DisposedBadge";
import { type AssetView, ViewSelect } from "@/components/assets/ViewSelect";
import { SummaryCards } from "@/components/assets/SummaryCards";
import { CategoryFilter } from "@/components/assets/CategoryFilter";
import { PAGE_SIZES, readPageSize, savePageSize } from "@/components/assets/page-size";
import { PageSizeSelect } from "@/components/assets/PageSizeSelect";
import { readPreference, savePreference } from "@/components/assets/preference";
import { LoadMore } from "@/components/assets/LoadMore";
import { useLoadMore } from "@/components/assets/use-load-more";
import {
  type AssetDto, type AssetPage, type AssetType, ASSET_TYPE_LABELS, ASSET_TYPE_ICONS, formatCurrency,
} from "@/types/assets";
import { DeleteAssetDialog } from "@/components/assets/DeleteAssetDialog";
import { MENU_ITEM, FOCUS, LINK, OUTLINE_BUTTON, PRIMARY_BUTTON, RING, DARK_TEXT } from "@/components/assets/styles";
import { BENEFICIARIES_AVAILABLE } from "@/components/assets/features";
import { uniqueAssets } from "@/components/assets/assets-summary";
import { BeneficiaryAssignmentDialog } from "@/components/assets/BeneficiaryAssignmentDialog";

function AssetIcon({ type }: { type: AssetType }) {
  const Icon = ASSET_TYPE_ICONS[type];
  return (
    <div className="w-9 h-9 rounded-lg bg-primary/10 flex items-center justify-center shrink-0">
      <Icon className="w-4.5 h-4.5 text-primary" />
    </div>
  );
}

/** An asset's page, keeping the chosen view in its address. */
function useEditPath() {
  const { search } = useLocation();
  return (asset: AssetDto) => `/assets/${asset.id}/edit${search}`;
}

interface AssetActions {
  onDelete: (asset: AssetDto, menuButton: HTMLElement | null) => void;
  onDispose: (asset: AssetDto, menuButton: HTMLElement | null) => void;
  onRestore: (asset: AssetDto, menuButton: HTMLElement | null) => void;
  onManageBeneficiaries: (asset: AssetDto) => void;
}

/** Where the pages that add or edit an asset send focus and requests on return. */
interface ReturnState {
  focusAssetId?: string;
  assignAssetId?: string;
}

/** The asset's name, linking to its page. */
function AssetLink({ asset, className }: { asset: AssetDto; className?: string }) {
  const editPath = useEditPath();
  return (
    <Link to={editPath(asset)} data-asset-id={asset.id} className={cn("font-medium text-foreground", LINK, className)}>
      {asset.name}
    </Link>
  );
}

function ActionsMenu({ asset, onDelete, onDispose, onRestore, onManageBeneficiaries }: AssetActions & { asset: AssetDto }) {
  const editPath = useEditPath();
  const { t } = useTranslation("assets");
  const trigger = useRef<HTMLButtonElement>(null);
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button ref={trigger} variant="ghost" size="icon" className={cn("h-8 w-8 hover:text-foreground", FOCUS)}
          aria-label={t("actions.moreActionsFor", { name: asset.name })}>
          <MoreHorizontal className="w-4 h-4" />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end">
        <DropdownMenuItem asChild className={MENU_ITEM}>
          <Link to={editPath(asset)}>
            <Pencil className="w-4 h-4 mr-2" aria-hidden="true" /> {t("actions.edit")}
          </Link>
        </DropdownMenuItem>
        <DropdownMenuItem asChild className={MENU_ITEM}>
          <Link to={editPath(asset)} state={{ focusField: "currentValue" }}>
            <DollarSign className="w-4 h-4 mr-2" aria-hidden="true" /> {t("actions.updateValue")}
          </Link>
        </DropdownMenuItem>
        {BENEFICIARIES_AVAILABLE && (
          <DropdownMenuItem className={MENU_ITEM} onClick={() => onManageBeneficiaries(asset)}>
            <Users className="w-4 h-4 mr-2" aria-hidden="true" /> {t("actions.manageBeneficiaries")}
          </DropdownMenuItem>
        )}
        {asset.isDisposed ? (
          <DropdownMenuItem className={MENU_ITEM} onClick={() => onRestore(asset, trigger.current)}>
            <ArchiveRestore className="w-4 h-4 mr-2" aria-hidden="true" /> {t("actions.restore")}
          </DropdownMenuItem>
        ) : (
          <DropdownMenuItem className={MENU_ITEM} onClick={() => onDispose(asset, trigger.current)}>
            <Archive className="w-4 h-4 mr-2" aria-hidden="true" /> {t("actions.dispose")}
          </DropdownMenuItem>
        )}
        <DropdownMenuSeparator />
        <DropdownMenuItem
          className={cn("text-destructive dark:text-red-400", MENU_ITEM)}
          onClick={() => onDelete(asset, trigger.current)}
        >
          <Trash2 className="w-4 h-4 mr-2" /> {t("actions.delete")}
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}

function BeneficiaryStatus({ has }: { has: boolean }) {
  const { t } = useTranslation("assets");
  if (has) {
    return (
      <span className="inline-flex items-center gap-1 text-sm text-green-800 dark:text-[hsl(var(--success))]">
        <CheckCircle2 className="w-4 h-4" /> {t("beneficiaryStatus.assigned")}
      </span>
    );
  }
  return <Badge variant="secondary" className="bg-primary/10 text-foreground border-0">{t("beneficiaryStatus.none")}</Badge>;
}

function AssetTable({ assets, ...actions }: AssetActions & { assets: AssetDto[] }) {
  const { t } = useTranslation("assets");
  return (
    <div>
      <Card className="bg-card border-border/50">
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t("table.name")}</TableHead>
              <TableHead className="text-right">{t("table.currentValue")}</TableHead>
              <TableHead className="text-right">{t("table.purchasePrice")}</TableHead>
              {BENEFICIARIES_AVAILABLE && <TableHead>{t("table.beneficiaries")}</TableHead>}
              <TableHead className="w-12" />
            </TableRow>
          </TableHeader>
          <TableBody>
            {assets.map((asset) => (
              <TableRow key={asset.id}>
                <TableCell>
                  <div className="flex items-center gap-3">
                    <AssetIcon type={asset.type} />
                    <div>
                      <AssetLink asset={asset} />
                      <p className="text-xs text-muted-foreground">{ASSET_TYPE_LABELS[asset.type]}</p>
                      {asset.isDisposed && <DisposedBadge />}
                    </div>
                  </div>
                </TableCell>
                <TableCell className="text-right font-semibold text-foreground">
                  {formatCurrency(asset.currentValue)}
                </TableCell>
                <TableCell className="text-right text-muted-foreground">
                  {asset.purchasePrice ? formatCurrency(asset.purchasePrice) : "—"}
                </TableCell>
                {BENEFICIARIES_AVAILABLE && (
                  <TableCell>
                    <BeneficiaryStatus has={asset.hasBeneficiaries} />
                  </TableCell>
                )}
                <TableCell>
                  <ActionsMenu asset={asset} {...actions} />
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </Card>
    </div>
  );
}

function CardGrid({ assets, ...actions }: AssetActions & { assets: AssetDto[] }) {
  return (
    <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-4">
      {assets.map((asset) => (
        // The name's link is stretched over the card, so the whole card opens the asset.
        <Card key={asset.id} className="relative bg-card border-border/50 hover:border-primary/30 transition-colors">
          <CardContent className="p-4">
            <div className="flex items-start justify-between gap-3">
              <div className="flex items-center gap-3 min-w-0">
                <AssetIcon type={asset.type} />
                <div className="min-w-0">
                  <AssetLink asset={asset} className="block truncate after:absolute after:inset-0" />
                  <p className="text-xs text-muted-foreground">{ASSET_TYPE_LABELS[asset.type]}</p>
                  {asset.isDisposed && <DisposedBadge />}
                </div>
              </div>
              <div className="relative z-10">
                <ActionsMenu asset={asset} {...actions} />
              </div>
            </div>
            <div className="flex items-center justify-between mt-3">
              <p className="text-lg font-bold text-foreground">{formatCurrency(asset.currentValue)}</p>
              <ChevronRight className="w-5 h-5 text-muted-foreground" aria-hidden="true" />
            </div>
          </CardContent>
        </Card>
      ))}
    </div>
  );
}


function LoadingState() {
  return (
    <div className="space-y-3">
      {[1, 2, 3].map((i) => (
        <Card key={i} className="bg-card border-border/50">
          <CardContent className="p-4">
            <div className="flex items-center gap-3">
              <Skeleton className="w-9 h-9 rounded-lg" />
              <div className="flex-1 space-y-2">
                <Skeleton className="h-4 w-40" />
                <Skeleton className="h-3 w-24" />
              </div>
              <Skeleton className="h-6 w-20" />
            </div>
          </CardContent>
        </Card>
      ))}
    </div>
  );
}

function NoMatches({ categories, onShowAll }: { categories: number; onShowAll: () => void }) {
  const { t } = useTranslation("assets");
  return (
    <div className="flex flex-col items-center justify-center py-16 text-center">
      <h2 className="text-lg font-semibold text-foreground mb-1">{t("empty.filteredTitle", { count: categories })}</h2>
      <p className="text-sm text-foreground mb-6 max-w-sm">{t("empty.filteredDescription")}</p>
      <Button type="button" variant="outline" className={OUTLINE_BUTTON} onClick={onShowAll}>{t("empty.showAll")}</Button>
    </div>
  );
}

/** A view with nothing in it, and the way to the assets that are elsewhere. */
function NothingHere({ title, action, onAction }: { title: string; action: string; onAction: () => void }) {
  return (
    <div className="flex flex-col items-center gap-4 py-16 text-center">
      <h2 className="text-lg font-semibold text-foreground">{title}</h2>
      <Button type="button" variant="outline" className={OUTLINE_BUTTON} onClick={onAction}>{action}</Button>
    </div>
  );
}

function LoadFailed({ message, reading, attempt, onRetry }: {
  message: string;
  /** Being tried again: the message and its button stay until the answer is known. */
  reading: boolean;
  /** Counts the failures; a new alert each time, so that a second one is announced too. */
  attempt: number;
  onRetry: () => void;
}) {
  const { t } = useTranslation("assets");
  return (
    <div className="flex flex-col items-center gap-4 py-8 text-center">
      <p key={attempt} role="alert" className="text-sm font-medium text-foreground">{message}</p>
      {/* aria-disabled, not disabled: focus stays here while it is read. */}
      <Button type="button" variant="outline" className={cn(OUTLINE_BUTTON, "aria-disabled:opacity-50")}
        aria-disabled={reading ? true : undefined} onClick={reading ? undefined : onRetry}>
        {t(reading ? "editor.retrying" : "editor.retry")}
      </Button>
      <p role="status" className="sr-only">{reading ? t("editor.retrying") : ""}</p>
    </div>
  );
}

function EmptyState() {
  const { t } = useTranslation("assets");
  return (
    <div className="flex flex-col items-center justify-center py-16 text-center">
      <div className="w-16 h-16 rounded-2xl bg-primary/10 flex items-center justify-center mb-4">
        <Package className="w-8 h-8 text-primary" />
      </div>
      <h2 className="text-lg font-semibold text-foreground mb-1">{t("empty.title")}</h2>
      <p className="text-sm text-foreground mb-6 max-w-sm">
        {t("empty.description")}
      </p>
      <Button asChild variant="gold" className={PRIMARY_BUTTON}>
        <Link to="/assets/new">
          <Plus className="w-4 h-4" aria-hidden="true" /> {t("empty.addFirst")}
        </Link>
      </Button>
    </div>
  );
}

export default function Assets() {
  const { t } = useTranslation("assets");
  // In the order the list offers them; none means all of them.
  const [categories, setCategories] = useState<AssetType[]>([]);
  const [pageSize, setPageSize] = useState(readPageSize);
  // Whether the size was changed under the filter now shown.
  const [resized, setResized] = useState(false);
  const [viewMode, setViewMode] = useState<"card" | "table">(() => {
    const stored = readPreference("assets-view-mode");
    return stored === "card" || stored === "table" ? stored : "card";
  });
  const [assetToDelete, setAssetToDelete] = useState<AssetDto | null>(null);
  // The menu item that asked is gone by the time the dialog closes.
  const afterAction = useRef<HTMLElement | null>(null);
  const ask = (open: (asset: AssetDto) => void) => (asset: AssetDto, menuButton: HTMLElement | null) => {
    afterAction.current = menuButton;
    open(asset);
  };
  // Outside the view of everything, a disposed or restored asset leaves the list.
  const leftTheView = () => { if (view !== "all") afterAction.current = heading.current; };
  const [beneficiaryAsset, setBeneficiaryAsset] = useState<AssetDto | null>(null);

  useEffect(() => {
    savePreference("assets-view-mode", viewMode);
  }, [viewMode]);

  // The view is in the address, so that it is kept when an asset's page is left again.
  const [searchParams, setSearchParams] = useSearchParams();
  const chosen = searchParams.get("view");
  const view: AssetView = chosen === "disposed" || chosen === "all" ? chosen : "active";
  const [viewChosen, setViewChosen] = useState(false);
  const [assetToDispose, setAssetToDispose] = useState<AssetDto | null>(null);
  const [assetToRestore, setAssetToRestore] = useState<AssetDto | null>(null);
  const { data: summary, isPending: totalling, isError: totalsFailed, isFetching: retotalling } = useAssetSummary();
  // Totals kept from before a change, and not read again yet, say nothing about what there is now.
  const totals = totalsFailed || retotalling ? undefined : summary;
  const queryParams = {
    ...(categories.length ? { type: categories.join(",") } : {}),
    ...(view === "active" ? {} : { disposed: view === "disposed" ? "true" as const : "all" as const }),
    limit: pageSize,
  };
  const queryClient = useQueryClient();
  useEffect(() => () => forgetFailedLists(queryClient), [queryClient]);
  // The last list that was on screen, to stay there if the next choice cannot be read.
  const lastShown = useRef<{ key: unknown[]; data: InfiniteData<AssetPage> }>();
  const list = useAssets(queryParams, !!lastShown.current?.data.pages[0]?.items.length);
  const { data, isLoading, isError, isFetching, isPlaceholderData, errorUpdateCount, refetch } = list;
  if (data && !isPlaceholderData) lastShown.current = { key: ["assets", "list", queryParams], data };
  // The choice "Try again" was pressed for, while it is being read. A choice that failed before
  // and is only being read again has not failed yet.
  const [retryingChoice, setRetryingChoice] = useState<string>();
  const choice = JSON.stringify(queryParams);
  const retrying = retryingChoice === choice && isFetching;
  // This choice could not be read, or is being tried again.
  const unread = (!data || isPlaceholderData) && errorUpdateCount > 0 && (isError || retrying);
  const last = unread ? lastShown.current : undefined;
  // Refreshed from the cache while it holds that list, so that a change made since stays made
  // when the cache no longer does.
  if (last) last.data = queryClient.getQueryData<InfiniteData<AssetPage>>(last.key) ?? last.data;
  const kept = last && uniqueAssets(last.data.pages);
  const stayed = !!kept?.length;
  const assets = data && uniqueAssets(data.pages);
  const filteredAssets = (stayed ? kept : assets) ?? [];
  const { added, loadMore } = useLoadMore(list, filteredAssets, `${categories.join(",")} ${view} ${pageSize}`);
  // What a filter found is said only once one has been chosen, not when the page opens.
  const [filtered, setFiltered] = useState(false);
  const chooseCategories = (next: AssetType[]) => { setFiltered(true); setResized(false); setCategories(next); };
  const choosePageSize = (size: number) => {
    setFiltered(true);
    setResized(true);
    resizing.current = true;
    savePageSize(size);
    // The list is read from the start, not shown as it was last read at this size.
    queryClient.removeQueries({ queryKey: ["assets", "list", { ...queryParams, limit: size }], exact: true });
    setPageSize(size);
  };
  const chooseView = (next: AssetView) => {
    setFiltered(true);
    setViewChosen(true);
    setSearchParams(next === "active" ? {} : { view: next }, { replace: true });
  };
  const everything = categories.length === 0 && view === "active" && !!data && !isPlaceholderData && !list.hasNextPage;

  // With no further page the button is gone, so focus goes to the first asset that arrived.
  useEffect(() => {
    if (!added?.last) return;
    if (added.firstId) document.querySelector<HTMLElement>(`[data-asset-id="${CSS.escape(added.firstId)}"]`)?.focus();
    else heading.current?.focus();
  }, [added]);

  // The list above the size choice changes height, so bring the choice back into view.
  const resizing = useRef(false);
  useEffect(() => {
    if (!resizing.current || isPlaceholderData || (!data && !isError)) return;
    resizing.current = false;
    const select = sizeSelect();
    if (select && select === document.activeElement) select.scrollIntoView?.({ block: "nearest", behavior: "instant" });
    // With too few assets the choice is gone, and its focus with it.
    if (!select && document.activeElement === document.body) heading.current?.focus();
  }, [pageSize, data, isError, isPlaceholderData]);

  // "Try again" goes once the list is read, and its focus would go with it.
  const retried = useRef(false);
  const retry = async () => {
    retried.current = true;
    setRetryingChoice(choice);
    await refetch();
    setRetryingChoice(undefined);
  };
  useEffect(() => {
    if (!retried.current || isError || isFetching || !data) return;
    retried.current = false;
    if (document.activeElement === document.body) (sizeSelect() ?? heading.current)?.focus();
  }, [data, isError, isFetching]);

  // Returning from the add or edit page: focus the saved asset, and open the
  // beneficiary dialog if that was asked for.
  const location = useLocation();
  const navigate = useNavigate();
  const heading = useRef<HTMLHeadingElement>(null);
  const bottom = useRef<HTMLDivElement>(null);
  const sizeSelect = () => bottom.current?.querySelector("select");
  const returned = location.state as ReturnState | null;
  // The list is being read again and nothing cached holds the asset just saved: what is
  // cached says nothing about what there is now.
  const arriving = !!returned?.focusAssetId && list.isFetching && filteredAssets.length === 0;
  useEffect(() => {
    if (!returned?.focusAssetId || !data) return;
    const link = document.querySelector<HTMLElement>(`[data-asset-id="${CSS.escape(returned.focusAssetId)}"]`);
    // Focus that the person has since moved elsewhere stays there.
    const untouched = [null, document.body, heading.current].includes(document.activeElement as HTMLElement);
    // The list is still being read, and the asset may be in it.
    if (!link && list.isFetching) {
      if (untouched) heading.current?.focus();
      return;
    }
    if (untouched) (link ?? heading.current)?.focus();
    const assignId = BENEFICIARIES_AVAILABLE ? returned.assignAssetId : undefined;
    if (assignId) {
      const loaded = uniqueAssets(data.pages).find((asset) => asset.id === assignId);
      // A new asset may be on a page that is not loaded.
      if (loaded) setBeneficiaryAsset(loaded);
      else getAsset(assignId).then(setBeneficiaryAsset, () => {});
    }
    navigate({ pathname: location.pathname, search: location.search }, { replace: true, state: null });
  }, [returned, data, list.isFetching, navigate, location.pathname, location.search]);

  const actions: AssetActions = {
    onDelete: ask(setAssetToDelete),
    onDispose: ask(setAssetToDispose),
    onRestore: ask(setAssetToRestore),
    onManageBeneficiaries: setBeneficiaryAsset,
  };
  function filterResult() {
    // What is shown while the size changes is the old page: the result is said once, when it is read.
    if (!filtered || isPlaceholderData) return "";
    // The message on screen says it.
    if (unread) return "";
    if (isLoading || arriving) return t("list.loading");
    if (isError && !data) return "";
    const type = categories.length === 0 ? t("filters.All")
      : categories.length > 3 ? t("categories.count", { count: categories.length })
      : categories.map((each) => t(`filters.${each}`)).join(", ");
    let filter = view === "active" ? type : `${t(`views.${view}`)}, ${type}`;
    if (view === "active" && viewChosen && categories.length === 0) filter = t("views.active");
    return filteredAssets.length
      ? t("list.shown", { filter, count: filteredAssets.length })
      : t("list.none", { filter });
  }
  const announcement = added && (added.count > 0 || added.last)
    ? [added.count > 0 ? t("list.added", { count: added.count }) : "", added.last ? t("list.allShown") : ""]
        .filter(Boolean).join(" ")
    : filterResult();

  return (
    <DashboardLayout>
      <Helmet>
        <title>{t("page.title")}</title>
      </Helmet>

      <div className={cn("space-y-6", DARK_TEXT)}>
        <SummaryCards allAssets={BENEFICIARIES_AVAILABLE && everything ? assets : undefined}
          list={{ stale: list.isRefetchError, refetch }} fallback={heading} />

        <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
          <h1 ref={heading} tabIndex={-1} className={cn("rounded-sm text-2xl font-bold text-foreground", RING)}>{t("page.heading")}</h1>
          <div className="flex flex-wrap items-center gap-3">
            <CategoryFilter value={categories} onChange={chooseCategories} />
            <ViewSelect value={view} onChange={chooseView} />
            <div className="flex border border-border rounded-lg overflow-hidden" role="group" aria-label={t("page.viewModeLabel")}>
              <button
                onClick={() => setViewMode("card")}
                className={cn(
                  "p-2 transition-colors",
                  viewMode === "card"
                    ? "bg-primary text-foreground dark:text-primary-foreground"
                    : "bg-secondary text-muted-foreground hover:text-foreground"
                )}
                aria-label={t("page.cardView")}
                aria-pressed={viewMode === "card"}
              >
                <LayoutGrid className="w-4 h-4" />
              </button>
              <button
                onClick={() => setViewMode("table")}
                className={cn(
                  "p-2 transition-colors",
                  viewMode === "table"
                    ? "bg-primary text-foreground dark:text-primary-foreground"
                    : "bg-secondary text-muted-foreground hover:text-foreground"
                )}
                aria-label={t("page.tableView")}
                aria-pressed={viewMode === "table"}
              >
                <List className="w-4 h-4" />
              </button>
            </div>
            <Button asChild variant="gold" className={cn("sm:w-auto w-full", PRIMARY_BUTTON)}>
              <Link to="/assets/new">
                <Plus className="w-4 h-4" aria-hidden="true" /> {t("page.addAsset")}
              </Link>
            </Button>
          </div>
        </div>

        {stayed && (
          <LoadFailed message={t("list.keptAfterFailure")} reading={retrying} attempt={errorUpdateCount}
            onRetry={retry} />
        )}

        {(isLoading && !stayed && !unread) || arriving ? (
          <LoadingState />
        ) : (isError || unread) && !assets && !stayed ? (
          <LoadFailed message={t("list.loadFailed")} reading={retrying} attempt={errorUpdateCount} onRetry={retry} />
        ) : filteredAssets.length === 0 ? (
          categories.length > 0 ? (
            <NoMatches categories={categories.length} onShowAll={() => {
              chooseCategories([]);
              if (view === "disposed") chooseView("all");
              // The button goes with the message.
              heading.current?.focus();
            }} />
          ) : view === "disposed" ? (
            <NothingHere title={t("views.noDisposed")} action={t("views.showActive")} onAction={() => { chooseView("active"); heading.current?.focus(); }} />
          ) : view === "active" && !summary && totalling ? (
            <LoadingState />
          ) : view === "active" && (!totals || totals.disposedAssets > 0) ? (
            // Without the totals it is not known that there are none at all.
            <NothingHere title={t("views.noActive")} action={t("views.showDisposed")}
              onAction={() => { chooseView("disposed"); heading.current?.focus(); }} />
          ) : <EmptyState />
        ) : (
          viewMode === "table" ? (
            <AssetTable assets={filteredAssets} {...actions} />
          ) : (
            <CardGrid assets={filteredAssets} {...actions} />
          )
        )}

        {!arriving && (isPlaceholderData || filteredAssets.length > PAGE_SIZES[0] || list.hasNextPage
          || (resized && (unread || isLoading))) && (
          <div ref={bottom} className="flex flex-wrap items-center justify-center gap-4">
            {/* Not while the list is out of date: a further page would not read the others again. */}
            {!list.isRefetchError && !isPlaceholderData && filteredAssets.length > 0 && list.hasNextPage && (
              <LoadMore loading={list.isFetchingNextPage} failed={list.isFetchNextPageError && !list.isFetching}
                onLoad={loadMore} />
            )}
            <PageSizeSelect value={pageSize} onChange={choosePageSize} />
          </div>
        )}
        {/* Always present, so what is put into it is announced. */}
        <p role="status" data-testid="list-status" className="sr-only">
          {announcement}
        </p>
      </div>

      <DeleteAssetDialog
        asset={assetToDelete}
        onClose={() => setAssetToDelete(null)}
        onDeleted={() => { afterAction.current = heading.current; }}
        returnFocusTo={afterAction}
      />

      <DisposeAssetDialog
        asset={assetToDispose}
        onClose={() => setAssetToDispose(null)}
        onDisposed={leftTheView}
        returnFocusTo={afterAction}
      />
      <RestoreAssetDialog
        asset={assetToRestore}
        onClose={() => setAssetToRestore(null)}
        onRestored={leftTheView}
        returnFocusTo={afterAction}
      />

      {beneficiaryAsset && (
        <BeneficiaryAssignmentDialog
          open={!!beneficiaryAsset}
          onOpenChange={(open) => { if (!open) setBeneficiaryAsset(null); }}
          asset={beneficiaryAsset}
        />
      )}
    </DashboardLayout>
  );
}
