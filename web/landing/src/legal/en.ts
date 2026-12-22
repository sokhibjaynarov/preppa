import type { LegalTexts } from './types.ts'

export const en: LegalTexts = {
  updated: 'Date of this text: 23 December 2026',
  operatorHeading: 'Who runs Preppa',
  operator: 'Operator',
  stir: 'TIN (STIR)',
  pinfl: 'PINFL',
  address: 'Address',
  privacy: ({ analytics }) => ({
    title: 'Privacy policy',
    description: 'What data Preppa collects, where it is kept, who sees it and when it is deleted.',
    sections: [
      {
        heading: 'What this text covers',
        paragraphs: [
          'Preppa is a service for home cooks to take orders through Telegram. This page describes the data of customers, cooks, couriers and visitors to this site. If the texts differ, the Uzbek one prevails.',
        ],
      },
      {
        heading: 'What we collect from customers',
        items: [
          'name (taken from Telegram, you can change it) and phone number;',
          'Telegram ID, username and chosen language;',
          'addresses: the point on the map, address text, entrance, floor, flat, landmark and note;',
          'orders, the comments on them and payment records;',
          'a photo of the card payment receipt, if you send one.',
        ],
        paragraphs: ['A cook can enter the name, phone number and address of a customer who does not use Telegram.'],
      },
      {
        heading: 'What we collect from cooks',
        items: [
          'name, phone number, district, photo, Telegram ID, username and language;',
          'the card number for transfers, the card holder and bank;',
          'the token of the cook’s bot (encrypted);',
          'menus, dishes and their photos, delivery terms, the kitchen point and pickup address, names and IDs of the connected Telegram groups;',
          'the name and phone number of the contact person at a shared address and the courier’s name (entered by the cook);',
          'a record of actions in the service: what was changed and when.',
        ],
      },
      {
        heading: 'Visitors to this site',
        paragraphs: [
          'The site has no forms to fill in and our pages set no cookies. If you open the bot with a button here, it is noted that you came from the site.',
          ...(analytics ? ['Visits are counted with Cloudflare Web Analytics, which does not use cookies.'] : []),
        ],
      },
      {
        heading: 'Why',
        paragraphs: [
          'The data is needed to take and deliver orders, contact the customer, keep payment records, send bot messages, work out the cook’s subscription, keep the service running and fix faults.',
        ],
      },
      {
        heading: 'Where it is kept',
        items: [
          'the main database (name, phone, address, orders) is on a server in Uzbekistan;',
          'encrypted backups of the database are on that server and in Cloudflare’s cloud (R2);',
          'photos of payment receipts are in a separate private Cloudflare R2 store, encrypted;',
          'photos of dishes and cooks are in Cloudflare R2: they are public images, open to anyone with the link.',
        ],
      },
      {
        heading: 'Who sees it',
        items: [
          'the customer’s cook: the name, phone number, address, orders, payments and receipts that belong to that cook. The customer in turn sees the cook’s name, photo, payment card and pickup place;',
          'the courier: only the delivery stops given to them (address, customer’s name, phone number, dishes and cash to collect). The link works for 24 hours. At a shared address the contact person’s number is shown, not the customers’;',
          'other cooks: nothing;',
          'the owner of Preppa: sees names, phone numbers and orders in the admin panel, but not personal addresses or receipt photos;',
          'Preppa support staff: see phone numbers partly hidden, and no personal addresses or receipt photos;',
          'a Preppa staff member may open a cook’s panel after giving a reason; this is logged.',
        ],
      },
      {
        heading: 'Who else receives data',
        items: [
          'Telegram: the bot and the Mini App run inside Telegram, and messages go through Telegram;',
          'Cloudflare: requests between the site, the Mini App, the bot and the server pass through Cloudflare’s network; the photos and backups named above are kept in R2;',
          'the map service (OpenFreeMap): your browser requests the map pictures from it, so it learns your IP address and which area you are looking at;',
          'Yandex or Google Maps: when a courier opens a route, the address point or text goes to them;',
          'payment services: if a cook pays the subscription through an app, WLCM and the chosen app receive the amount and the period. Card details never reach Preppa;',
          'Sentry: when something fails, a technical report may be sent; request contents and user data are not attached to it.',
        ],
      },
      {
        heading: 'How long it is kept',
        items: [
          'receipt photos: 90 days;',
          'copies of messages the bot sent: 30 days (some service notices, such as billing ones, longer);',
          'records of bot errors: 90 days; numbers of incoming Telegram messages: 7 days;',
          'backups: 7 days on the server, 30 days in Cloudflare R2;',
          'technical logs: limited in size, old entries are overwritten;',
          'profiles, orders and payment records: kept as the cook’s accounts and not deleted automatically.',
        ],
      },
      {
        heading: 'Seeing, correcting and deleting',
        paragraphs: [
          'You see your orders and addresses in the Mini App, and change your name, language, addresses and reminder there. A deleted address is no longer shown to you but stays in the history of earlier orders.',
          'You delete your data yourself: in the Mini App of any cook you order from, with the “Delete my data” button at the very bottom of the “Profile” page. The name, phone number, Telegram ID, username, personal addresses, comments and receipt photos are deleted at all cooks at once.',
          'Before that there must be no order still to be handed over, no unpaid amount, no cash that a courier took and the cook has not confirmed, and no receipt the cook has not looked at. If you are a cook yourself, your cook’s account stays. The data of a customer who does not use Telegram is deleted by the cook who added them: ask that cook.',
          'The cook keeps the order history with its amounts, without your name. Messages delivered in Telegram stay in the cook’s chat; their copies on the server are deleted after 30 days. Each encrypted backup is kept for up to 30 days, and after that the data is gone from it too.',
          'To change your phone number or get a copy of your data, write to the contact below.',
        ],
      },
    ],
  }),
  terms: {
    title: 'Terms for cooks',
    description: 'What Preppa does for a cook, the free trial, the monthly invoice and how to stop.',
    sections: [
      {
        heading: 'What Preppa does',
        paragraphs: [
          'Preppa gives a cook a Telegram bot and a Mini App: the menu is posted to groups, customers order, lists are prepared, payments are recorded, and there is a courier link and reports. Preppa does not cook or deliver food. If the texts differ, the Uzbek one prevails.',
        ],
      },
      {
        heading: 'The bot and the customers',
        items: [
          'the cook creates the bot in Telegram, and it belongs to the cook’s Telegram account;',
          'Preppa sets the bot’s name, photo, commands and menu button and sends service messages through it;',
          'the customer list is the cook’s: other cooks do not see it. The privacy policy says how the data is used.',
        ],
      },
      {
        heading: 'Free trial',
        paragraphs: [
          'The trial is free. The bot reminds you 3 days before it ends. The account does not close by itself when the trial ends: the monthly fee starts. No fee is charged for a month that the trial partly covers.',
        ],
      },
      {
        heading: 'Monthly invoice',
        items: [
          'the invoice for the past calendar month (Tashkent time) arrives in the platform bot;',
          'the amount follows your plan: a monthly fee and, if the plan has one, a fee per order (cancelled orders do not count). If the amount is zero, there is no invoice;',
          'the invoice states the date to pay by and the ways to pay; it is paid in full;',
          'after that date the bot reminds you; after 7 days the account is marked overdue, and the service keeps working;',
          'a wrong invoice is cancelled with a reason.',
        ],
      },
      {
        heading: 'Money for orders',
        paragraphs: [
          'Customers pay the cook directly, in cash or to the cook’s card. Preppa does not receive or hold that money and takes no percentage of it. Preppa does not check receipts: the cook checks that the money arrived and confirms it.',
        ],
      },
      {
        heading: 'What the cook is responsible for',
        items: [
          'the quality of the food, hygiene and delivery;',
          'the permits and taxes this work requires;',
          'the correctness of the menu, prices, portions, delivery terms and payment card;',
          'giving the courier link only to their own courier.',
        ],
      },
      {
        heading: 'Suspending an account',
        paragraphs: ['Preppa may suspend a cook’s account, giving the reason. While it is suspended, no new menu can be published.'],
      },
      {
        heading: 'How to stop',
        paragraphs: [
          'To stop using the service, write to the contact below: the account is closed and no new invoices are issued. Invoices already issued are not cancelled by this. If you just stop using it without writing, the account is closed after 30 days without activity, and an invoice may be issued before then. The bot stays yours.',
          'If you have a question or a disagreement about these terms, write to us.',
        ],
      },
    ],
  },
}
