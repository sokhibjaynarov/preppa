/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Username (without @) of the platform bot used by the Telegram Login Widget. */
  readonly VITE_PLATFORM_BOT_USERNAME?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
