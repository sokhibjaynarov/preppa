import { AuditTable } from '../audit/AuditTable.tsx'

/** "Audit": the audit rows of one cook. */
export function AuditTab({ cookId }: { cookId: number }) {
  return <AuditTable cookId={cookId} />
}
