import { Photo } from './Photo.tsx'

/** A dish's small picture at the start of a row: a list of dishes without photos still reads as a list of dishes. */
export function DishThumb({ name, url }: { name: string; url: string | null }) {
  return <Photo name={name} url={url} width={56} height={56} className="size-14 shrink-0 rounded-control text-xl" />
}
