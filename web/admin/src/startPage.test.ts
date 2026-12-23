/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { expect, it } from 'vitest'

it('the page says what to do when its script never comes, in each language', () => {
  document.body.innerHTML = /<div id="root">[\s\S]*<\/div>/.exec(readFileSync(`${process.cwd()}/index.html`, 'utf8'))![0]
  expect([...document.querySelectorAll('#root p')].map((line) => [(line as HTMLElement).lang, line.textContent])).toEqual([
    ['', 'Ochilmasa, yopib, qaytadan oching.'],
    ['ru', 'Если не открывается, закройте и откройте снова.'],
    ['en', "If it doesn't open, close it and open it again."],
  ])
})
