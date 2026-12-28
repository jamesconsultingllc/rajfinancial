import type { ComponentProps } from "react";
import { describe, it, expect } from "vitest";
import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import {
  Drawer,
  DrawerClose,
  DrawerContent,
  DrawerDescription,
  DrawerFooter,
  DrawerHeader,
  DrawerTitle,
  DrawerTrigger,
} from "../drawer";

function DrawerFixture(props: ComponentProps<typeof Drawer>) {
  return (
    <>
      <button type="button">Before</button>
      <Drawer {...props}>
        <DrawerTrigger>Open drawer</DrawerTrigger>
        <DrawerContent>
          <DrawerHeader>
            <DrawerTitle>Drawer title</DrawerTitle>
            <DrawerDescription>Drawer description</DrawerDescription>
          </DrawerHeader>
          <button type="button">First action</button>
          <DrawerFooter>
            <DrawerClose>Close</DrawerClose>
          </DrawerFooter>
        </DrawerContent>
      </Drawer>
      <button type="button">After</button>
    </>
  );
}

async function openWithKeyboard(props: ComponentProps<typeof Drawer> = {}) {
  const user = userEvent.setup();
  render(<DrawerFixture {...props} />);
  const trigger = screen.getByRole("button", { name: "Open drawer" });
  trigger.focus();
  await user.keyboard("{Enter}");
  const dialog = await screen.findByRole("dialog", { name: "Drawer title" });
  return { user, trigger, dialog };
}

/**
 * jsdom runs no CSS animations, so end a pending exit animation the way a browser would. Radix
 * reads `CSS.escape` here, which jsdom lacks; the polyfill comes from `@testing-library/jest-dom`.
 */
function finishExitAnimation(element: HTMLElement) {
  if (!element.isConnected) return;
  const event = new Event("animationend");
  Object.defineProperty(event, "animationName", { value: getComputedStyle(element).animationName });
  act(() => {
    element.dispatchEvent(event);
  });
}

describe("Drawer keyboard accessibility", () => {
  it("moves focus into the drawer content when opened", async () => {
    await openWithKeyboard();

    await waitFor(() => expect(screen.getByRole("button", { name: "First action" })).toHaveFocus());
  });

  it("keeps Tab and Shift+Tab focus inside the open drawer", async () => {
    const { user } = await openWithKeyboard();
    const firstAction = screen.getByRole("button", { name: "First action" });
    const close = screen.getByRole("button", { name: "Close" });
    await waitFor(() => expect(firstAction).toHaveFocus());

    await user.tab();
    expect(close).toHaveFocus();
    await user.tab();
    expect(firstAction).toHaveFocus();

    await user.tab({ shift: true });
    expect(close).toHaveFocus();
    await user.tab({ shift: true });
    expect(firstAction).toHaveFocus();
  });

  it("closes on Escape and returns focus to the trigger", async () => {
    const { user, trigger, dialog } = await openWithKeyboard();
    await waitFor(() => expect(screen.getByRole("button", { name: "First action" })).toHaveFocus());

    await user.keyboard("{Escape}");

    finishExitAnimation(dialog);
    await waitFor(() => expect(dialog).not.toBeInTheDocument());
    await waitFor(() => expect(trigger).toHaveFocus());
  });

  it("honours autoFocus={false}: focus stays on the trigger", async () => {
    const { trigger } = await openWithKeyboard({ autoFocus: false });

    expect(trigger).toHaveFocus();
  });

  it("does not move focus by default when modal={false}", async () => {
    const { trigger } = await openWithKeyboard({ modal: false });

    expect(trigger).toHaveFocus();
  });
});
