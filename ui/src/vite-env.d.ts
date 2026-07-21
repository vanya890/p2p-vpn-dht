/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_TWILIO_USERNAME?: string
  readonly VITE_TWILIO_CREDENTIAL?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
