import { AlertDialog } from '@astryxdesign/core/AlertDialog'
import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { SegmentedControl, SegmentedControlItem } from '@astryxdesign/core/SegmentedControl'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { TextArea } from '@astryxdesign/core/TextArea'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useToast } from '@astryxdesign/core/Toast'
import { useDeferredValue, useMemo, useState, type FormEvent } from 'react'
import { useResetTemplate, useSaveTemplate, useTemplates } from '../../api/settings.ts'
import { MAX_TEMPLATE_LENGTH, type MessageTemplate, type TemplateLang } from '../../api/types.ts'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { t } from '../../i18n/index.ts'
import { LANGUAGE_NAMES, LANGUAGES } from '../../i18n/language.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from '../cook/mutationErrors.ts'

type Row = MessageTemplate & Record<string, unknown>

/** Texts applied to a bot only while it is set up (profile, commands, menu button): an edit does not reach existing bots. */
function isBotProfileKey(key: string): boolean {
  return key === 'bot.description' || key === 'bot.short_description' || key === 'bot.menu_button' || key.startsWith('cmd.')
}

function templateLang(value: string): TemplateLang {
  return value === 'ru' || value === 'en' ? value : 'uz'
}

/** The shared bot texts: a prefix filter, a language switch, one text edited at a time. */
export function TemplatesCard() {
  const [prefix, setPrefix] = useState('')
  const [lang, setLang] = useState<TemplateLang>('uz')
  const [editing, setEditing] = useState<MessageTemplate | null>(null)
  const deferredPrefix = useDeferredValue(prefix.trim())
  const templates = useTemplates(deferredPrefix, lang)
  const rows = useMemo<Row[]>(() => (templates.data ?? []).map((item) => ({ ...item })), [templates.data])

  const columns = useMemo<TableColumn<Row>[]>(
    () => [
      { key: 'key', header: t('templates.col.key'), width: proportional(2, { minWidth: 180 }) },
      { key: 'text', header: t('templates.col.text'), width: proportional(4, { minWidth: 240 }) },
      {
        key: 'isDefault',
        header: '',
        width: pixel(130),
        // A key with no catalog entry (defaultText null) has nothing to compare with: never marked as edited.
        // Plain supporting text: a Badge is for counts only here, and "edited" needs no action.
        renderCell: (item) =>
          item.isDefault === false && item.defaultText != null ? (
            <Text type="supporting" color="secondary">
              {t('templates.edited')}
            </Text>
          ) : null,
      },
      {
        key: 'edit',
        header: '',
        width: pixel(140),
        renderCell: (item) => (
          <Button
            label={t('templates.edit')}
            tooltip={t('templates.editFor', { key: item.key })}
            size="sm"
            variant="secondary"
            onClick={() => setEditing(item)}
          />
        ),
      },
    ],
    [],
  )

  return (
    <VStack gap={4}>
      <Heading level={2}>{t('templates.title')}</Heading>
      <Text color="secondary" textWrap="pretty">
        {t('templates.description')}
      </Text>
      <HStack gap={3} vAlign="end" wrap="wrap">
        <TextInput
          label={t('templates.prefix')}
          description={t('templates.prefixHint')}
          value={prefix}
          onChange={setPrefix}
          autoComplete="off"
          width={280}
        />
        <SegmentedControl label={t('templates.lang')} value={lang} onChange={(value) => setLang(templateLang(value))}>
          {LANGUAGES.map((item) => (
            <SegmentedControlItem key={item} value={item} label={LANGUAGE_NAMES[item]} />
          ))}
        </SegmentedControl>
      </HStack>
      {lang === 'en' && <Banner status="info" title={t('templates.enProfileNote')} />}
      {templates.isPending ? (
        <PageLoading />
      ) : templates.isError ? (
        <QueryError onRetry={() => void templates.refetch()} />
      ) : rows.length === 0 ? (
        <EmptyState title={t('templates.empty')} />
      ) : (
        <Table<Row> data={rows} columns={columns} idKey="key" hasHover aria-label={t('templates.table')} />
      )}
      {editing !== null && <TemplateDialog key={`${editing.key}:${editing.lang}`} template={editing} onClose={() => setEditing(null)} />}
    </VStack>
  )
}

function TemplateDialog({ template, onClose }: { template: MessageTemplate; onClose: () => void }) {
  const save = useSaveTemplate()
  const reset = useResetTemplate()
  const [confirmingReset, setConfirmingReset] = useState(false)
  const showToast = useToast()
  const [text, setText] = useState(template.text)
  const errors = fieldErrors(save.error)
  const canReset = template.isDefault === false && template.defaultText != null

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (save.isPending) return
    save.mutate(
      { key: template.key, lang: template.lang, text },
      {
        onSuccess: () => {
          showToast({ body: t('templates.saved'), uniqueID: 'template-saved' })
          onClose()
        },
      },
    )
  }

  return (
    <>
      <Dialog isOpen onOpenChange={(open) => !open && onClose()} purpose="form" width={640}>
        <VStack as="form" gap={4} onSubmit={handleSubmit}>
          <DialogHeader title={t('templates.editTitle')} onOpenChange={(open) => !open && onClose()} />
          <Text type="supporting" color="secondary">{`${template.key} · ${template.lang}`}</Text>
          {isBotProfileKey(template.key) && <Banner status="info" title={t('templates.newBotsOnly')} />}
          {isBotProfileKey(template.key) && template.lang === 'en' && (
            <Banner status="warning" title={t('templates.enProfileNote')} />
          )}
          {save.isError && !errors.text && (
            <Banner status="error" title={mutationErrorTitle(save.error, t('templates.invalid'), t('templates.failed'))} />
          )}
          <TextArea
            label={t('templates.text')}
            value={text}
            onChange={setText}
            maxLength={MAX_TEMPLATE_LENGTH}
            htmlMaxLength={MAX_TEMPLATE_LENGTH}
            rows={8}
            isRequired
            status={errorStatus(errors.text)}
            width="100%"
          />
          <HStack gap={2} hAlign="end">
            {canReset && <Button label={t('templates.reset')} variant="secondary" onClick={() => setConfirmingReset(true)} />}
            <Button label={t('common.close')} variant="ghost" onClick={onClose} />
            <Button type="submit" label={t('templates.save')} variant="primary" isLoading={save.isPending} />
          </HStack>
        </VStack>
      </Dialog>
      {confirmingReset && (
        <AlertDialog
          isOpen
          onOpenChange={(open) => !open && setConfirmingReset(false)}
          title={t('templates.resetTitle')}
          description={`${t('templates.resetConfirm')} ${template.defaultText ?? ''}`}
          actionLabel={t('templates.resetAction')}
          cancelLabel={t('templates.resetCancel')}
          isActionLoading={reset.isPending}
          onAction={() =>
            reset.mutate(
              { key: template.key, lang: template.lang },
              {
                onSuccess: () => {
                  showToast({
                    body: t('templates.resetDone'),
                    uniqueID: 'template-reset',
                  })
                  onClose()
                },
                onError: () => {
                  setConfirmingReset(false)
                  showToast({
                    body: t('templates.resetFailed'),
                    uniqueID: 'template-reset-failed',
                  })
                },
              },
            )
          }
        />
      )}
    </>
  )
}
