import type { Plugin } from 'vite'

type Texts = Record<string, string>

/** The dictionary a module exports under its language's name (`code` is plain JavaScript by now). */
async function readTexts(code: string, language: string): Promise<Texts> {
  const module = (await import(`data:text/javascript;base64,${Buffer.from(code).toString('base64')}`)) as Record<string, Texts>
  return module[language]!
}

/**
 * The three dictionaries have the same keys, and each is longer than what gzip looks back at (32 KB): every key was
 * downloaded three times. In the build, Russian and English are lists of texts in the order of the Uzbek keys.
 * That is about 10 KB gzip less of the 250 KB budget, all of it in the first file the app loads.
 */
export function shareTextKeys(): Plugin {
  return {
    name: 'share-text-keys',
    apply: 'build',
    enforce: 'post',
    transform: {
      filter: { id: /[\\/]src[\\/]i18n[\\/](?:ru|en)\.ts$/ },
      async handler(code, id) {
        const language = id.slice(-5, -3)
        const uz = await this.load({ id: `${id.slice(0, -5)}uz.ts` })
        const texts = await readTexts(code, language)
        const inOrder = Object.keys(await readTexts(uz.code!, 'uz')).map((key) => texts[key])
        return {
          code: [
            "import { uz } from './uz.ts'",
            `const texts = ${JSON.stringify(inOrder)}`,
            `export const ${language} = Object.fromEntries(Object.keys(uz).map((key, index) => [key, texts[index]]))`,
          ].join('\n'),
          map: null,
        }
      },
    },
  }
}
