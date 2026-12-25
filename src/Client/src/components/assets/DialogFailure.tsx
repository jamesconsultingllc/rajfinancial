import { AlertCircle } from "lucide-react";

export function DialogFailure({ message }: { message: string }) {
  return (
    <p role="alert" className="flex gap-1.5 text-sm font-medium text-foreground">
      <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-destructive" aria-hidden="true" />
      {message}
    </p>
  );
}
