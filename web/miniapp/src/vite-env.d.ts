/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** The privacy policy on the landing page (https://<landing>/privacy/); empty where it is not published. */
  readonly VITE_PRIVACY_URL?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
