import { useEffect, useRef, useState } from "react";
import { Link, useLocation, useNavigate } from "react-router-dom";
import { useTranslation } from "react-i18next";
import type { TFunction } from "i18next";
import { Logo } from "@/components/Logo";
import { ThemeToggle } from "@/components/ThemeToggle";
import { Button } from "@/components/ui/button";
import { useAuth } from "@/auth/useAuth";
import { useAuthProfile } from "@/hooks/use-auth-profile";
import { Avatar, AvatarFallback, AvatarImage } from "@/components/ui/avatar";
import { Badge } from "@/components/ui/badge";
import { Alert, AlertDescription } from "@/components/ui/alert";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import {
  Home,
  LayoutDashboard,
  TrendingUp,
  Shield,
  Users,
  Settings,
  LogOut,
  User,
  Bell,
  Search,
  Menu,
  X,
  ChevronLeft,
  Package,
  UserCog,
  ClipboardList,
  BarChart3,
  AlertCircle,
} from "lucide-react";
import { cn } from "@/lib/utils";

interface NavItem {
  icon: typeof Home;
  label: string;
  path: string;
}

interface NavSection {
  title: string;
  dataTestId: string;
  items: NavItem[];
}

const activeItemClass = "bg-primary/10 text-[hsl(43_82%_26%)] dark:text-primary";

const clientNavSections = (t: TFunction): NavSection[] => [
  {
    title: "",
    dataTestId: "nav-main",
    items: [
      { icon: Home, label: t("common:menu.home"), path: "/" },
      { icon: LayoutDashboard, label: t("common:menu.dashboard"), path: "/dashboard" },
    ],
  },
  {
    title: t("common:menu.myMoney"),
    dataTestId: "my-money",
    items: [
      { icon: Package, label: t("common:menu.assets"), path: "/assets" },
    ],
  },
  {
    title: t("common:menu.planning"),
    dataTestId: "planning",
    items: [
      { icon: Users, label: t("common:menu.beneficiaries"), path: "/contacts" },
    ],
  },
];

const adminNavSections: NavSection[] = [
  {
    title: "",
    dataTestId: "nav-main",
    items: [
      { icon: Home, label: "Home", path: "/" },
    ],
  },
  {
    title: "Administration",
    dataTestId: "administration",
    items: [
      { icon: LayoutDashboard, label: "Dashboard", path: "/admin/dashboard" },
      { icon: UserCog, label: "User Management", path: "/admin/users" },
      { icon: ClipboardList, label: "Audit Logs", path: "/admin/audit" },
      { icon: BarChart3, label: "System Reports", path: "/admin/reports" },
    ],
  },
  {
    title: "My Account",
    dataTestId: "my-account",
    items: [
      { icon: TrendingUp, label: "My Portfolio", path: "/dashboard" },
      { icon: Package, label: "Assets", path: "/assets" },
    ],
  },
];

/**
 * Dashboard layout with sidebar navigation, top bar, and user menu.
 *
 * @description Uses MSAL auth for user info and sign out.
 * Integrates with useAuthProfile to display API-sourced profile data
 * (admin badge, profile completion status).
 * Responsive sidebar collapses on mobile with overlay.
 */
export function DashboardLayout({ children, fill }: {
  children: React.ReactNode;
  /** The page is a full-height column ending in its own bar, such as a form's actions. */
  fill?: boolean;
}) {
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false);
  const [mobileOpen, setMobileOpen] = useState(false);
  const location = useLocation();
  const { t } = useTranslation("routes");
  const main = useRef<HTMLElement>(null);
  const navigate = useNavigate();
  const content = useRef<HTMLDivElement>(null);
  const menuButton = useRef<HTMLButtonElement>(null);
  const closeButton = useRef<HTMLButtonElement>(null);

  /** Closes the small-screen drawer and leaves focus on the button that opens it. */
  function closeDrawer() {
    // Focus cannot move into an inert element, so this cannot wait for the effect.
    content.current?.removeAttribute("inert");
    setMobileOpen(false);
    menuButton.current?.focus();
  }

  useEffect(() => {
    content.current?.toggleAttribute("inert", mobileOpen);
    if (!mobileOpen) return;
    closeButton.current?.focus();
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") closeDrawer();
    };
    // The drawer is the permanent sidebar on wider screens, where nothing may stay inert.
    const wide = window.matchMedia("(min-width: 768px)");
    const onWidth = (event: MediaQueryListEvent) => {
      if (event.matches) setMobileOpen(false);
    };
    document.addEventListener("keydown", onKeyDown);
    wide.addEventListener("change", onWidth);
    return () => {
      document.removeEventListener("keydown", onKeyDown);
      wide.removeEventListener("change", onWidth);
    };
  }, [mobileOpen]);

  const { user, logout, isAdmin } = useAuth();
  const { profile, isLoading: isProfileLoading } = useAuthProfile();

  // Use auth state (from Entra claims) for admin badge; profile API for completion status
  const showAdminBadge = isAdmin;
  const showProfileIncompleteBanner = !isProfileLoading && profile != null && profile.displayName === "";

  const displayUser = {
    name: profile?.displayName || user?.name || "User",
    email: user?.email ?? "",
    initials: user?.initials ?? "U",
  };

  const navSections = isAdmin ? adminNavSections : clientNavSections(t);

  return (
    <div className="min-h-screen bg-background flex">
      {!mobileOpen && <a
        href="#main-content"
        className="sr-only bg-background text-foreground underline focus:not-sr-only focus:fixed focus:start-2 focus:top-2 focus:z-[60] focus:p-3"
        onClick={(event) => {
          // Move focus without adding a hash entry that the router would treat as navigation.
          event.preventDefault();
          main.current?.focus();
        }}
      >
        {t("skip")}
      </a>}

      {/* Mobile overlay */}
      {mobileOpen && (
        <div
          className="fixed inset-0 z-40 bg-background/80 backdrop-blur-sm md:hidden"
          onClick={closeDrawer}
        />
      )}

      {/* Sidebar */}
      <aside
        data-testid="sidebar"
        className={cn(
          "fixed inset-y-0 left-0 z-50 flex flex-col max-md:bg-sidebar border-r border-sidebar-border duration-300 motion-reduce:transition-none",
          sidebarCollapsed ? "w-16" : "w-64",
          // Off-screen links must not stay in the tab order on small screens.
          // Visibility must change at once on opening, so that focus can move in.
          mobileOpen
            ? "translate-x-0 transition-[transform,width]"
            : "-translate-x-full max-md:invisible md:translate-x-0 transition-all"
        )}
      >
        {/* Sidebar header */}
        <div className={cn("flex items-center h-16 px-4 border-b border-sidebar-border", sidebarCollapsed && "justify-center")}>
          {sidebarCollapsed ? (
            <div className="w-8 h-8 rounded-lg bg-primary flex items-center justify-center">
              <span className="text-primary-foreground font-bold text-sm">R</span>
            </div>
          ) : (
            <Logo size="sm" />
          )}
          {mobileOpen && (
            <button
              ref={closeButton}
              type="button"
              onClick={closeDrawer}
              aria-label={t("closeMenu")}
              className="ml-auto rounded-md p-1.5 text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-gold-dark dark:focus-visible:ring-ring md:hidden"
            >
              <X className="w-5 h-5" aria-hidden="true" />
            </button>
          )}
        </div>

        {/* Nav items */}
        <nav className="flex-1 py-4 px-2 space-y-4 overflow-y-auto">
          {navSections.map((section) => (
            <div
              key={section.dataTestId}
              data-testid={section.dataTestId}
              role={section.title ? "group" : undefined}
              aria-labelledby={section.title ? `nav-${section.dataTestId}` : undefined}
            >
              {section.title && (
                <p
                  id={`nav-${section.dataTestId}`}
                  className={cn("text-[0.8125rem] font-semibold text-foreground mb-2 px-3", sidebarCollapsed && "sr-only")}
                >
                  {section.title}
                </p>
              )}
              <div className="space-y-1">
                {section.items.map((item) => {
                  const isActive = location.pathname === item.path
                    || (item.path === "/assets" && location.pathname.startsWith("/assets/"));
                  return (
                    <Link
                      key={item.path}
                      to={item.path}
                      aria-current={isActive ? "page" : undefined}
                      onClick={() => { if (mobileOpen) closeDrawer(); }}
                      className={cn(
                        "flex items-center gap-3 px-3 py-2.5 rounded-lg text-sm font-medium transition-colors",
                        isActive
                          ? activeItemClass
                          : "text-sidebar-foreground hover:bg-sidebar-accent hover:text-sidebar-accent-foreground",
                        sidebarCollapsed && "justify-center px-2"
                      )}
                      title={sidebarCollapsed ? item.label : undefined}
                    >
                      <item.icon className="w-5 h-5 shrink-0" aria-hidden="true" />
                      {!sidebarCollapsed && <span>{item.label}</span>}
                    </Link>
                  );
                })}
              </div>
            </div>
          ))}
        </nav>

        {/* Sidebar footer */}
        <div className={cn("p-2 border-t border-sidebar-border space-y-1", sidebarCollapsed && "flex flex-col items-center")}>
          <Link
            to="/settings"
            aria-current={location.pathname.startsWith("/settings") ? "page" : undefined}
            title={sidebarCollapsed ? t("common:menu.settings") : undefined}
            onClick={() => { if (mobileOpen) closeDrawer(); }}
            className={cn(
              "flex items-center gap-3 px-3 py-2.5 rounded-lg text-sm font-medium transition-colors",
              location.pathname.startsWith("/settings")
                ? activeItemClass
                : "text-sidebar-foreground hover:bg-sidebar-accent",
              sidebarCollapsed && "justify-center px-2"
            )}
          >
            <Settings className="w-5 h-5 shrink-0" aria-hidden="true" />
            {!sidebarCollapsed && <span>{t("common:menu.settings")}</span>}
          </Link>
          <button
            onClick={() => logout()}
            title={sidebarCollapsed ? t("common:menu.logOut") : undefined}
            className={cn(
              "flex items-center gap-3 px-3 py-2.5 rounded-lg text-sm font-medium text-foreground hover:bg-sidebar-accent transition-colors w-full",
              sidebarCollapsed && "justify-center px-2"
            )}
          >
            <LogOut className="w-5 h-5 shrink-0 text-destructive" aria-hidden="true" />
            {!sidebarCollapsed && <span>{t("common:menu.logOut")}</span>}
          </button>
        </div>

        {/* Collapse button - desktop only */}
        <button
          onClick={() => setSidebarCollapsed(!sidebarCollapsed)}
          aria-label={t(sidebarCollapsed ? "expandSidebar" : "collapseSidebar")}
          className="hidden md:flex absolute -right-3 top-20 w-6 h-6 rounded-full bg-card border border-border items-center justify-center text-muted-foreground hover:text-foreground transition-colors"
        >
          <ChevronLeft className={cn("w-3.5 h-3.5 transition-transform", sidebarCollapsed && "rotate-180")} aria-hidden="true" />
        </button>
      </aside>

      {/* Main content area */}
      <div ref={content} className={cn("flex-1 min-w-0 flex flex-col transition-all duration-300", sidebarCollapsed ? "md:ml-16" : "md:ml-64")}>
        {/* Top bar */}
        <header className="sticky top-0 z-30 h-16 bg-card/90 backdrop-blur-xl border-b border-border/30 flex items-center px-4 md:px-6 gap-4">
          {/* Mobile menu button */}
          <button
            ref={menuButton}
            data-testid="mobile-menu-toggle"
            onClick={() => setMobileOpen(!mobileOpen)}
            className="md:hidden text-foreground p-1.5"
            aria-label={t(mobileOpen ? "closeMenu" : "openMenu")}
          >
            {mobileOpen ? <X className="w-5 h-5" aria-hidden="true" /> : <Menu className="w-5 h-5" aria-hidden="true" />}
          </button>

          {/* Search */}
          <div className="flex-1 max-w-md">
            <div className="relative">
              <Search className="absolute left-3 top-1/2 -translate-y-1/2 w-4 h-4 text-muted-foreground" aria-hidden="true" />
              <input
                type="text"
                placeholder="Search accounts, transactions..."
                className="w-full h-9 pl-9 pr-4 rounded-lg bg-secondary border-none text-sm text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-2 focus:ring-ring"
              />
            </div>
          </div>

          {/* Right side */}
          <div className="flex items-center gap-2">
            <ThemeToggle />

            {/* Notifications */}
            <Button variant="ghost" size="icon" className="relative" aria-label="Notifications">
              <Bell className="w-5 h-5" aria-hidden="true" />
              <span className="absolute top-1.5 right-1.5 w-2 h-2 rounded-full bg-destructive" />
            </Button>

            {/* User menu */}
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <button className="flex items-center gap-2 p-1.5 rounded-lg hover:bg-secondary transition-colors">
                  <Avatar className="w-8 h-8">
                    <AvatarImage />
                    <AvatarFallback className="bg-primary/20 text-foreground dark:text-primary text-xs font-semibold">
                      {displayUser.initials}
                    </AvatarFallback>
                  </Avatar>
                  {!sidebarCollapsed && (
                    <span className="hidden lg:block max-w-48 truncate text-sm font-medium text-foreground">
                      {displayUser.name}
                    </span>
                  )}
                </button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align="end" className="w-56">
                <DropdownMenuLabel>
                  <div className="flex flex-col">
                    <div className="flex items-center gap-2">
                      <span className="min-w-0 [overflow-wrap:anywhere]">{displayUser.name}</span>
                      {showAdminBadge && (
                        <Badge
                          data-testid="admin-badge"
                          variant="secondary"
                          className="text-xs px-1.5 py-0 bg-primary/10 text-primary"
                        >
                          <Shield className="w-3 h-3 mr-1" aria-hidden="true" />
                          Admin
                        </Badge>
                      )}
                    </div>
                    <span className="text-xs font-normal text-muted-foreground">{displayUser.email}</span>
                  </div>
                </DropdownMenuLabel>
                <DropdownMenuSeparator />
                <DropdownMenuItem onClick={() => navigate("/settings/profile")}>
                  <User className="w-4 h-4 mr-2" aria-hidden="true" />
                  Profile
                </DropdownMenuItem>
                <DropdownMenuItem onClick={() => navigate("/settings")}>
                  <Settings className="w-4 h-4 mr-2" aria-hidden="true" />
                  Settings
                </DropdownMenuItem>
                <DropdownMenuSeparator />
                <DropdownMenuItem onClick={() => logout()} className="text-destructive">
                  <LogOut className="w-4 h-4 mr-2" aria-hidden="true" />
                  Log out
                </DropdownMenuItem>
              </DropdownMenuContent>
            </DropdownMenu>
          </div>
        </header>

        {/* Page content */}
        <main id="main-content" ref={main} tabIndex={-1} className={cn("flex-1 p-4 md:p-6 focus:outline-none", fill && "flex flex-col pb-0 md:pb-0")}>
          {showProfileIncompleteBanner && (
            <Alert
              data-testid="profile-incomplete-banner"
              className="mb-4 border-primary/30 bg-primary/5"
            >
              <AlertCircle className="h-4 w-4 text-primary" />
              <AlertDescription className="flex items-center justify-between">
                <span>Complete your profile to unlock all features.</span>
                <Button
                  variant="goldOutline"
                  size="sm"
                  onClick={() => navigate("/settings/profile")}
                >
                  Complete Profile
                </Button>
              </AlertDescription>
            </Alert>
          )}
          {children}
        </main>
      </div>
    </div>
  );
}
