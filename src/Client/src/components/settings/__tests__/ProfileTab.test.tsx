import { render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { profile } from "@/locales/en/settings.json";
import { ProfileTab } from "../ProfileTab";

vi.mock("@/auth/useAuth", () => ({ useAuth: () => ({ user: null }) }));
vi.mock("@/hooks/use-auth-profile", () => ({ useAuthProfile: () => ({ isLoading: false }) }));
vi.mock("@/hooks/use-update-profile", () => ({ useUpdateProfile: () => ({ mutate: vi.fn() }) }));

describe("Profile preferences", () => {
  it.each([
    [profile.locale, "English (US)"],
    [profile.timezone, "America/New York"],
    [profile.currency, "USD"],
  ])(
    "names the combobox by its visible %s label, not its value",
    (name, value) => {
      render(<ProfileTab />);
      const trigger = screen.getByRole("combobox", { name });
      expect(screen.getByLabelText(name)).toBe(trigger);
      expect(trigger).toHaveTextContent(value);
    },
  );
});
