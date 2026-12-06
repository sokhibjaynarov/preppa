import { BotErrorsPanel } from '../monitoring/BotErrorsPanel.tsx'

/** "Xatolar": the cook's failed Telegram calls (also the cook's bot errors the owner bot reports). */
export function ErrorsTab({ cookId }: { cookId: number }) {
  return <BotErrorsPanel cookId={cookId} />
}
