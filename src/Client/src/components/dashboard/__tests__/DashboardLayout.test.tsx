import { render, screen, waitFor, within } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { DashboardLayout } from "@/components/dashboard/DashboardLayout";
import { ThemeProvider } from "@/hooks/use-theme";
import { AUTH_PROFILE_QUERY_KEY } from "@/hooks/use-auth-profile";
import { apiClient } from "@/services/api-client";

vi.mock("@/services/api-client", () => ({ apiClient: vi.fn() }));
vi.mock("@/auth/useAuth", () => ({
  useAuth: () => ({
    isAuthenticated: true,
    isLoading: false,
    user: { name: "Token Name", email: "sam@example.com", initials: "TN", roles: ["Client"] },
    logout: vi.fn(),
    isAdmin: false,
  }),
}));

const mockApiClient = vi.mocked(apiClient);

function renderLayout() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <ThemeProvider>
      <QueryClientProvider client={queryClient}>
        <MemoryRouter>
          <DashboardLayout>content</DashboardLayout>
        </MemoryRouter>
      </QueryClientProvider>
    </ThemeProvider>,
  );
  return queryClient;
}

const header = () => within(screen.getByRole("banner"));

describe("DashboardLayout header name", () => {
  beforeEach(() => {
    mockApiClient.mockReset();
  });

  it("shows the token's name until the profile has loaded", () => {
    mockApiClient.mockImplementation(() => new Promise(() => {}));

    renderLayout();

    expect(header().getByText("Token Name")).toBeInTheDocument();
  });

  it("shows the saved name once loaded, and a newly saved one", async () => {
    mockApiClient.mockResolvedValue({ displayName: "Saved Name" });

    const queryClient = renderLayout();

    expect(await header().findByText("Saved Name")).toBeInTheDocument();
    expect(header().queryByText("Token Name")).not.toBeInTheDocument();

    queryClient.setQueryData(AUTH_PROFILE_QUERY_KEY, { displayName: "Newer Name" });
    expect(await header().findByText("Newer Name")).toBeInTheDocument();
  });

  it("keeps the token's name when no name is saved", async () => {
    mockApiClient.mockResolvedValue({ displayName: "" });

    const queryClient = renderLayout();

    await waitFor(() => expect(queryClient.getQueryData(AUTH_PROFILE_QUERY_KEY)).toBeDefined());
    expect(header().getByText("Token Name")).toBeInTheDocument();
  });
});
