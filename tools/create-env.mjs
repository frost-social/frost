// 開発用の .env を、.env.example から作る。パスワードはランダムな値にする。
//
// リポジトリのルートの .env.example を写して .env を作る。値が空で、名前が _PASSWORD で終わる項目には、
// ランダムな値（48 桁の 16 進数）を入れる。それ以外の空の項目は、空のまま残して知らせる。作った値は画面に出さない。
//
// .env がすでにあれば、上書きせずに止まる。PostgreSQL のパスワードは最初に起動したときにデータベースに
// 保存されるので、.env だけを作り直しても、データベースのパスワードは変わらないため。
//
// 動かし方（リポジトリのルートで）: node tools/create-env.mjs

import { randomBytes } from 'node:crypto'
import { existsSync, readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'

const root = join(import.meta.dirname, '..')
const envFile = join(root, '.env')

if (existsSync(envFile)) {
  console.error('.env はすでにあります。上書きしません。')
  console.error('作り直すときは、.env を消し、データベースのデータも消してから（docker compose down -v）実行してください。')
  process.exit(1)
}

const generated = []
const empty = []

const example = readFileSync(join(root, '.env.example'), 'utf8')
const lines = example.split(/\r?\n/).map((line) => {
  const name = line.match(/^\s*([A-Za-z_][A-Za-z0-9_]*)=\s*$/)?.[1]
  if (name === undefined) return line

  if (name.endsWith('_PASSWORD')) {
    generated.push(name)
    return `${name}=${randomBytes(24).toString('hex')}`
  }

  empty.push(name)
  return line
})

// 改行を LF にそろえて書く
// ・wx を付けると、.env がすでにあるときは、上書きせずに例外になる
writeFileSync(envFile, lines.join('\n'), { flag: 'wx' })

console.log(`.env を作りました: ${envFile}`)

for (const name of generated) {
  console.log(`  ${name}: ランダムな値を入れました（画面には出しません）`)
}

for (const name of empty) {
  console.warn(`${name} は空のままです。必要なら .env に書いてください。`)
}
