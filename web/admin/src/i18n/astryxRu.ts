import type { RuntimeCatalog } from '@astryxdesign/core/i18n'

/**
 * Russian for the Astryx strings that Astryx's own `ru-RU` catalog does not have (yet): without them a Russian panel
 * shows and announces these in English. Astryx's own text wins as soon as there is one.
 */
export const astryxRu: RuntimeCatalog = {
  '@astryx.dateInput.calendarDescription': 'Даты по календарю: {calendar}',
  '@astryx.dateInput.formatHint': 'например, {example}',
  '@astryx.dateInput.nonexistentDate': '{named, select, yes {Укажите существующую дату ({calendar})} other {Укажите существующую дату}}',
  '@astryx.dateInput.outOfRangeDate': '{bounds, select, both {Укажите дату с {min} по {max}} min {Укажите дату не раньше {min}} max {Укажите дату не позже {max}} other {Укажите доступную дату}}',
  '@astryx.dropdownMenu.backTo': 'Назад: {parent}',
  '@astryx.field.errorFallback': 'Неверное значение',
  '@astryx.field.labelTooltip': 'Подробнее: {label}',
  '@astryx.fileInput.fileSize.bytes': '{size, number, ::group-off} Б',
  '@astryx.fileInput.fileSize.kilobytes': '{size, number, ::.# group-off} КБ',
  '@astryx.fileInput.fileSize.megabytes': '{size, number, ::.# group-off} МБ',
  '@astryx.infoTip.label': 'Подробнее',
  '@astryx.inputClearButton.tooltip': 'Очистить',
  '@astryx.kbd.key.alt': 'Alt',
  '@astryx.kbd.key.altShort': 'Alt',
  '@astryx.kbd.key.backspace': 'Backspace',
  '@astryx.kbd.key.command': 'Command',
  '@astryx.kbd.key.control': 'Control',
  '@astryx.kbd.key.controlShort': 'Ctrl',
  '@astryx.kbd.key.down': 'Стрелка вниз',
  '@astryx.kbd.key.enter': 'Enter',
  '@astryx.kbd.key.escape': 'Escape',
  '@astryx.kbd.key.escapeShort': 'Esc',
  '@astryx.kbd.key.left': 'Стрелка влево',
  '@astryx.kbd.key.plus': 'Плюс',
  '@astryx.kbd.key.right': 'Стрелка вправо',
  '@astryx.kbd.key.shift': 'Shift',
  '@astryx.kbd.key.shiftShort': 'Shift',
  '@astryx.kbd.key.tab': 'Tab',
  '@astryx.kbd.key.up': 'Стрелка вверх',
  '@astryx.kbd.key.windowsShort': 'Win',
  '@astryx.kbd.shortcut': '{shortcut} + {key}',
  '@astryx.numberInput.invalidNumber': 'Неверное число',
  '@astryx.scrollRegion.label': 'Содержимое',
  '@astryx.switch.loading': 'Загрузка',
  '@astryx.table.sort.priority': 'Приоритет {rank, number} из {total, number}',
  '@astryx.textArea.counter': '{count, number}/{limit, number}',
}
