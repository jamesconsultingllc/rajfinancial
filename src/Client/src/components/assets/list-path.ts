/** The list as it was left: the pages of an asset carry its chosen view in their address. */
export function listPath(search: string): string {
  const view = new URLSearchParams(search).get("view");
  return view ? `/assets?view=${encodeURIComponent(view)}` : "/assets";
}
