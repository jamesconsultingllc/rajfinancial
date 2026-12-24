import { useState, useEffect, useRef } from "react";
import { useTranslation } from "react-i18next";
import { Link, useLocation, useNavigate } from "react-router-dom";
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
  LayoutGrid, List,
} from "lucide-react";
import { cn } from "@/lib/utils";
import { useAssets } from "@/services/asset-service";
import { computeAssetsSummary } from "@/components/assets/assets-summary";
import {
  type AssetDto, type AssetType, ASSET_TYPE_LABELS, ASSET_TYPE_ICONS, formatCurrency,
} from "@/types/assets";
import { DeleteAssetDialog } from "@/components/assets/DeleteAssetDialog";
import { LINK, OUTLINE_BUTTON } from "@/components/assets/styles";
import { BeneficiaryAssignmentDialog } from "@/components/assets/BeneficiaryAssignmentDialog";

const FILTER_VALUES: (AssetType | "All")[] = [
  "All", "RealEstate", "Vehicle", "Investment", "Retirement", "BankAccount", "Business", "Other",
];

function SummaryCards({ assets }: { assets: AssetDto[] }) {
  const { t } = useTranslation("assets");
  const summary = computeAssetsSummary(assets);
  const cards = [
    { label: t("summary.totalValue"), value: formatCurrency(summary.totalValue), accent: true },
    { label: t("summary.count"), value: String(summary.count) },
    { label: t("summary.topCategory"), value: summary.topCategory },
    {
      label: t("summary.needsAttention"),
      value: String(summary.needsAttention),
      warning: summary.needsAttention > 0,
    },
  ];

  return (
    <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
      {cards.map((c) => (
        <Card key={c.label} className="bg-card border-border/50">
          <CardContent className="p-4">
            <p className="text-sm text-muted-foreground">{c.label}</p>
            <p
              className={cn(
                "text-2xl font-bold mt-1",
                c.accent && "text-primary",
                c.warning && "text-destructive"
              )}
            >
              {c.value}
            </p>
          </CardContent>
        </Card>
      ))}
    </div>
  );
}

function AssetIcon({ type }: { type: AssetType }) {
  const Icon = ASSET_TYPE_ICONS[type];
  return (
    <div className="w-9 h-9 rounded-lg bg-primary/10 flex items-center justify-center shrink-0">
      <Icon className="w-4.5 h-4.5 text-primary" />
    </div>
  );
}

const editPath = (asset: AssetDto) => `/assets/${asset.id}/edit`;

/** Where the pages that add or edit an asset send focus and requests on return. */
interface ReturnState {
  focusAssetId?: string;
  assignAssetId?: string;
}

/** The asset's name, linking to its page. */
function AssetLink({ asset, className }: { asset: AssetDto; className?: string }) {
  return (
    <Link to={editPath(asset)} data-asset-id={asset.id} className={cn("font-medium text-foreground", LINK, className)}>
      {asset.name}
    </Link>
  );
}

function ActionsMenu({ asset, onDelete, onManageBeneficiaries }: {
  asset: AssetDto;
  onDelete: (asset: AssetDto) => void;
  onManageBeneficiaries: (asset: AssetDto) => void;
}) {
  const { t } = useTranslation("assets");
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" size="icon" className="h-8 w-8" aria-label={t("actions.moreActions")}>
          <MoreHorizontal className="w-4 h-4" />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end">
        <DropdownMenuItem asChild>
          <Link to={editPath(asset)}>
            <Pencil className="w-4 h-4 mr-2" aria-hidden="true" /> {t("actions.edit")}
          </Link>
        </DropdownMenuItem>
        <DropdownMenuItem asChild>
          <Link to={editPath(asset)} state={{ focusField: "currentValue" }}>
            <DollarSign className="w-4 h-4 mr-2" aria-hidden="true" /> {t("actions.updateValue")}
          </Link>
        </DropdownMenuItem>
        <DropdownMenuItem onClick={() => onManageBeneficiaries(asset)}>
          <Users className="w-4 h-4 mr-2" /> {t("actions.manageBeneficiaries")}
        </DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuItem
          className="text-destructive focus:text-destructive"
          onClick={() => onDelete(asset)}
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
      <span className="inline-flex items-center gap-1 text-sm text-[hsl(var(--success))]">
        <CheckCircle2 className="w-4 h-4" /> {t("beneficiaryStatus.assigned")}
      </span>
    );
  }
  return <Badge variant="secondary" className="bg-primary/10 text-primary border-0">{t("beneficiaryStatus.none")}</Badge>;
}

function AssetTable({ assets, onDelete, onManageBeneficiaries }: {
  assets: AssetDto[];
  onDelete: (asset: AssetDto) => void;
  onManageBeneficiaries: (asset: AssetDto) => void;
}) {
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
              <TableHead>{t("table.beneficiaries")}</TableHead>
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
                    </div>
                  </div>
                </TableCell>
                <TableCell className="text-right font-semibold text-foreground">
                  {formatCurrency(asset.currentValue)}
                </TableCell>
                <TableCell className="text-right text-muted-foreground">
                  {asset.purchasePrice ? formatCurrency(asset.purchasePrice) : "—"}
                </TableCell>
                <TableCell>
                  <BeneficiaryStatus has={asset.hasBeneficiaries} />
                </TableCell>
                <TableCell>
                  <ActionsMenu asset={asset} onDelete={onDelete} onManageBeneficiaries={onManageBeneficiaries} />
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </Card>
    </div>
  );
}

function CardGrid({ assets, onDelete, onManageBeneficiaries }: {
  assets: AssetDto[];
  onDelete: (asset: AssetDto) => void;
  onManageBeneficiaries: (asset: AssetDto) => void;
}) {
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
                </div>
              </div>
              <div className="relative z-10">
                <ActionsMenu asset={asset} onDelete={onDelete} onManageBeneficiaries={onManageBeneficiaries} />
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

function NoMatches({ onShowAll }: { onShowAll: () => void }) {
  const { t } = useTranslation("assets");
  return (
    <div className="flex flex-col items-center justify-center py-16 text-center">
      <h2 className="text-lg font-semibold text-foreground mb-1">{t("empty.filteredTitle")}</h2>
      <p className="text-sm text-foreground mb-6 max-w-sm">{t("empty.filteredDescription")}</p>
      <Button type="button" variant="outline" onClick={onShowAll}>{t("empty.showAll")}</Button>
    </div>
  );
}

function LoadFailed({ onRetry }: { onRetry: () => void }) {
  const { t } = useTranslation("assets");
  return (
    <div className="flex flex-col items-center gap-4 py-16 text-center">
      <p role="alert" className="text-sm font-medium text-foreground">{t("list.loadFailed")}</p>
      <Button type="button" variant="outline" className={OUTLINE_BUTTON} onClick={onRetry}>{t("editor.retry")}</Button>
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
      <h3 className="text-lg font-semibold text-foreground mb-1">{t("empty.title")}</h3>
      <p className="text-sm text-muted-foreground mb-6 max-w-sm">
        {t("empty.description")}
      </p>
      <Button asChild variant="gold">
        <Link to="/assets/new">
          <Plus className="w-4 h-4" aria-hidden="true" /> {t("empty.addFirst")}
        </Link>
      </Button>
    </div>
  );
}

export default function Assets() {
  const { t } = useTranslation("assets");
  const [activeFilter, setActiveFilter] = useState<AssetType | "All">("All");
  const [viewMode, setViewMode] = useState<"card" | "table">(() => {
    const stored = localStorage.getItem("assets-view-mode");
    return stored === "card" || stored === "table" ? stored : "card";
  });
  const [assetToDelete, setAssetToDelete] = useState<AssetDto | null>(null);
  const [beneficiaryAsset, setBeneficiaryAsset] = useState<AssetDto | null>(null);

  useEffect(() => {
    localStorage.setItem("assets-view-mode", viewMode);
  }, [viewMode]);

  const queryParams = activeFilter === "All" ? undefined : { type: activeFilter };
  const { data: assets, isLoading, isError, refetch } = useAssets(queryParams);
  const filteredAssets = assets ?? [];

  // Returning from the add or edit page: focus the saved asset, and open the
  // beneficiary dialog if that was asked for.
  const location = useLocation();
  const navigate = useNavigate();
  const heading = useRef<HTMLHeadingElement>(null);
  const returned = location.state as ReturnState | null;
  useEffect(() => {
    if (!returned?.focusAssetId || !assets) return;
    const link = document.querySelector<HTMLElement>(`[data-asset-id="${CSS.escape(returned.focusAssetId)}"]`);
    (link ?? heading.current)?.focus();
    const assign = assets.find((asset) => asset.id === returned.assignAssetId);
    if (assign) setBeneficiaryAsset(assign);
    navigate(location.pathname, { replace: true, state: null });
  }, [returned, assets, navigate, location.pathname]);

  return (
    <DashboardLayout>
      <Helmet>
        <title>{t("page.title")}</title>
      </Helmet>

      <div className="space-y-6">
        {!isLoading && filteredAssets.length > 0 && (
          <SummaryCards assets={assets ?? []} />
        )}

        <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
          <h1 ref={heading} tabIndex={-1} className="text-2xl font-bold text-foreground focus:outline-none">{t("page.heading")}</h1>
          <div className="flex items-center gap-3">
            <div className="flex border border-border rounded-lg overflow-hidden" role="group" aria-label={t("page.viewModeLabel")}>
              <button
                onClick={() => setViewMode("card")}
                className={cn(
                  "p-2 transition-colors",
                  viewMode === "card"
                    ? "bg-primary text-primary-foreground"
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
                    ? "bg-primary text-primary-foreground"
                    : "bg-secondary text-muted-foreground hover:text-foreground"
                )}
                aria-label={t("page.tableView")}
                aria-pressed={viewMode === "table"}
              >
                <List className="w-4 h-4" />
              </button>
            </div>
            <Button asChild variant="gold" className="sm:w-auto w-full">
              <Link to="/assets/new">
                <Plus className="w-4 h-4" aria-hidden="true" /> {t("page.addAsset")}
              </Link>
            </Button>
          </div>
        </div>

        <div className="flex flex-wrap gap-2" role="radiogroup" aria-label={t("page.filterLabel")}>
          {FILTER_VALUES.map((value) => (
            <button
              key={value}
              role="radio"
              aria-checked={activeFilter === value}
              onClick={() => setActiveFilter(value)}
              className={cn(
                "px-3 py-1.5 rounded-full text-sm font-medium transition-colors",
                activeFilter === value
                  ? "bg-primary text-primary-foreground"
                  : "bg-secondary text-muted-foreground hover:text-foreground"
              )}
            >
              {t(`filters.${value}`)}
            </button>
          ))}
        </div>

        {isLoading ? (
          <LoadingState />
        ) : isError && !assets ? (
          <LoadFailed onRetry={() => refetch()} />
        ) : filteredAssets.length === 0 ? (
          activeFilter === "All" ? <EmptyState /> : <NoMatches onShowAll={() => setActiveFilter("All")} />
        ) : (
          viewMode === "table" ? (
            <AssetTable assets={filteredAssets} onDelete={setAssetToDelete} onManageBeneficiaries={setBeneficiaryAsset} />
          ) : (
            <CardGrid assets={filteredAssets} onDelete={setAssetToDelete} onManageBeneficiaries={setBeneficiaryAsset} />
          )
        )}
      </div>

      <DeleteAssetDialog asset={assetToDelete} onClose={() => setAssetToDelete(null)} />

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
