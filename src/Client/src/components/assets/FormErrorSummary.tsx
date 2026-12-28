import { forwardRef, type ReactNode, useId } from "react";
import { AlertCircle } from "lucide-react";
import { cn } from "@/lib/utils";
import { LINK } from "./styles";

interface FormErrorSummaryProps {
  title: string;
  /** Text for a failure that belongs to no field. */
  message?: string;
  fields: { id: string; message: string }[];
  /** A way out of the failure. */
  action?: ReactNode;
}

/** Takes focus when saving is blocked or fails, and links to each field in error. */
export const FormErrorSummary = forwardRef<HTMLDivElement, FormErrorSummaryProps>(
  function FormErrorSummary({ title, message, fields, action }, ref) {
    const titleId = useId();
    return (
      <div
        ref={ref}
        tabIndex={-1}
        role="group"
        aria-labelledby={titleId}
        className="mt-4 rounded-lg border-2 border-destructive bg-card p-4 focus:outline-none focus-visible:ring-2 focus-visible:ring-destructive"
      >
        <div className="flex gap-3">
          <AlertCircle className="mt-0.5 h-5 w-5 shrink-0 text-destructive" aria-hidden="true" />
          <div className="min-w-0">
            <h2 id={titleId} className="text-base font-bold leading-6 text-foreground">{title}</h2>
            {message && <p className="mt-1 text-sm text-foreground">{message}</p>}
            {fields.length > 0 && (
              <ul className="mt-1">
                {fields.map((field) => (
                  <li key={field.id}>
                    <a
                      href={`#${field.id}`}
                      className={cn("inline-flex min-h-6 items-center py-0.5 text-sm text-foreground underline underline-offset-4", LINK)}
                      onClick={(event) => {
                        event.preventDefault();
                        const control = document.getElementById(field.id);
                        control?.focus({ preventScroll: true });
                        control?.scrollIntoView({ block: "center" });
                      }}
                    >
                      {field.message}
                    </a>
                  </li>
                ))}
              </ul>
            )}
            {action}
          </div>
        </div>
      </div>
    );
  },
);
