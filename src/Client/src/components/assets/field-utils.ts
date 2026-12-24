import { useTranslation } from "react-i18next";

export const fieldId = (path: string) => `asset-${path.replace(/\./g, "-")}`;

/** Translates a message key that may carry a value for its text, such as `errors.maxLength.name|200`. */
export function useMessage() {
  const { t } = useTranslation("assets");
  return (message: string) => {
    const [key, ...rest] = message.split("|");
    const value = rest.join("|");
    return t(key, { max: value, detail: value });
  };
}
