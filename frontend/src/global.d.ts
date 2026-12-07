export {}

declare global {
  interface Window {
    /** Set by /config.js at runtime; overrides the build-time API URL. */
    __API_URL__?: string
  }
}
