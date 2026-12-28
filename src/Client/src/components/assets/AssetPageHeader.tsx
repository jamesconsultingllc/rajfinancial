import { type ReactNode, useEffect, useRef } from "react";
import { useTranslation } from "react-i18next";
import { Link, useLocation } from "react-router-dom";
import { ChevronLeft } from "lucide-react";
import { cn } from "@/lib/utils";
import { listPath } from "./list-path";
import { LINK } from "./styles";

/** Breadcrumb and page heading. The heading takes focus when the page opens. */
export function AssetPageHeader({ title, actions }: { title: string; actions?: ReactNode }) {
  const { t } = useTranslation("assets");
  const { search } = useLocation();
  const heading = useRef<HTMLHeadingElement>(null);

  useEffect(() => {
    heading.current?.focus();
  }, []);

  return (
    <div>
      <nav aria-label={t("editor.breadcrumbLabel")}>
        <Link to={listPath(search)} className={cn("inline-flex min-h-6 items-center gap-1 text-sm font-medium text-foreground", LINK)}>
          <ChevronLeft className="h-4 w-4" aria-hidden="true" />
          {t("editor.breadcrumb")}
        </Link>
      </nav>
      <div className="mt-1 flex min-h-10 items-center justify-between gap-4">
        <h1 ref={heading} tabIndex={-1} className="min-w-0 break-words text-2xl font-bold text-foreground focus:outline-none">
          {title}
        </h1>
        {actions}
      </div>
    </div>
  );
}
