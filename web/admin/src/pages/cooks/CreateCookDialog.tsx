import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { FileInput } from '@astryxdesign/core/FileInput'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router'
import { useCreateCook } from '../../api/cooks.ts'
import { MAX_COOK_DISTRICT_LENGTH, MAX_COOK_NAME_LENGTH } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from '../cook/mutationErrors.ts'

/** The photo limit of the API (`ImageProcessor.MaxBytes`). */
const MAX_PHOTO_BYTES = 10 * 1024 * 1024

/** Empty (once the form was sent) or longer than the API takes. */
function localError(value: string, max: number, submitted: boolean): string | undefined {
  const trimmed = value.trim()
  if (trimmed.length > max) return t('createCook.tooLong', { max })
  if (submitted && trimmed === '') return t('createCook.required')
  return undefined
}

/**
 * Owner only, "Oshpaz yaratish" (cook handover spec, design 01/02): a cook with no owner and no bot. It is set up
 * through "Oshpaz nomidan kirish" and handed over later; on success its card opens.
 */
export function CreateCookDialog({ onClose }: { onClose: () => void }) {
  const create = useCreateCook()
  const navigate = useNavigate()
  const [clientRequestId] = useState(() => crypto.randomUUID())
  const [name, setName] = useState('')
  const [district, setDistrict] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const [submitted, setSubmitted] = useState(false)
  const server = fieldErrors(create.error)
  const nameError = localError(name, MAX_COOK_NAME_LENGTH, submitted) ?? server.name
  const districtError = localError(district, MAX_COOK_DISTRICT_LENGTH, submitted) ?? server.district
  const photoError = server.file ?? server.photo

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    setSubmitted(true)
    if (create.isPending || localError(name, MAX_COOK_NAME_LENGTH, true) || localError(district, MAX_COOK_DISTRICT_LENGTH, true)) return
    create.mutate(
      { clientRequestId, name: name.trim(), district: district.trim(), photo },
      { onSuccess: (cook) => void navigate(`/cooks/${cook.id}`) },
    )
  }

  return (
    <Dialog isOpen onOpenChange={(open) => !open && onClose()} purpose="form" width={520}>
      <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={t('createCook.title')}>
        <DialogHeader title={t('createCook.title')} onOpenChange={(open) => !open && onClose()} />
        <Text textWrap="pretty">{t('createCook.description')}</Text>
        {create.isError && Object.keys(server).length === 0 && (
          <Banner status="error" title={mutationErrorTitle(create.error, t('createCook.failed'), t('createCook.failed'))} />
        )}
        <TextInput
          label={t('createCook.name')}
          value={name}
          onChange={setName}
          description={t('createCook.nameHint', { max: MAX_COOK_NAME_LENGTH })}
          status={errorStatus(nameError)}
          isRequired
          width="100%"
        />
        <TextInput
          label={t('createCook.district')}
          value={district}
          onChange={setDistrict}
          status={errorStatus(districtError)}
          isRequired
          width="100%"
        />
        <FileInput
          label={t('createCook.photo')}
          value={photo}
          onChange={(files) => setPhoto(Array.isArray(files) ? (files[0] ?? null) : files)}
          accept="image/jpeg,image/png,image/webp"
          maxSize={MAX_PHOTO_BYTES}
          description={t('createCook.photoHint')}
          status={errorStatus(photoError)}
          isOptional
          width="100%"
        />
        <HStack gap={2} hAlign="end">
          <Button label={t('common.close')} variant="ghost" onClick={onClose} />
          <Button type="submit" label={t('createCook.submit')} variant="primary" isLoading={create.isPending} />
        </HStack>
      </VStack>
    </Dialog>
  )
}
