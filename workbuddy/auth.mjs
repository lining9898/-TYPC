// Server only. Run behind an HTTPS reverse proxy, on a single instance.
import { createServer } from 'node:http'
import { randomBytes } from 'node:crypto'
import { pathToFileURL } from 'node:url'

const api = 'https://www.workbuddy.cn/openapi/v2/'
const nonce = () => randomBytes(24).toString('base64url')
const scope = 'user.localassistant.readable user.localassistant.invokable'

export function createAuthServer(env, request = fetch) {
  const { WB_CLIENT_ID: client, WB_CLIENT_SECRET: secret, WB_ORIGIN: origin } = env
  if (!client || !secret || !origin || !origin.startsWith('https://') || new URL(origin).origin !== origin)
    throw new Error('Configure WB_CLIENT_ID, WB_CLIENT_SECRET and WB_ORIGIN (HTTPS origin without trailing slash)')
  const redirect = origin + '/callback'
  const states = new Map(), tickets = new Map()
  const sweep = () => {
    for (const map of [states, tickets])
      for (const [key, entry] of map) if (entry.until <= Date.now()) map.delete(key)
  }
  const timer = setInterval(sweep, 30000)
  timer.unref()
  const server = createServer(async (req, res) => {
    const done = (status, text) => { res.statusCode = status; res.end(text) }
    res.setHeader('Cache-Control', 'no-store')
    res.setHeader('Referrer-Policy', 'no-referrer')
    res.setHeader('Content-Security-Policy', "default-src 'none'; frame-ancestors 'none'")
    res.setHeader('X-Content-Type-Options', 'nosniff')
    res.setHeader('Content-Type', 'text/plain; charset=utf-8')
    try {
      sweep()
      const url = new URL(req.url, origin)
      if (req.method === 'GET' && url.pathname === '/login') {
        if (states.size + tickets.size > 500) return done(429, '请稍后再试')
        const state = nonce(), cookie = nonce()
        states.set(state, { cookie, until: Date.now() + 600000 })
        res.setHeader('Set-Cookie', '__Host-typc=' + cookie + '; HttpOnly; Secure; SameSite=Lax; Path=/; Max-Age=600')
        const params = new URLSearchParams({response_type:'code', client_id:client, redirect_uri:redirect, scope, state, prompt:'consent'})
        res.setHeader('Location', api + 'authorize?' + params)
        return done(302, '')
      }
      if (req.method === 'GET' && url.pathname === '/callback') {
        const state = url.searchParams.get('state'), code = url.searchParams.get('code')
        const entry = states.get(state)
        if (!entry || !code || !(req.headers.cookie || '').split(/; */).includes('__Host-typc=' + entry.cookie))
          return done(403, '授权无效或已过期，请返回 CAD 重新登录。')
        states.delete(state)
        res.setHeader('Set-Cookie','__Host-typc=; HttpOnly; Secure; SameSite=Lax; Path=/; Max-Age=0')
        const response = await request(api + 'token', {
          method:'POST', redirect:'error', signal:AbortSignal.timeout(15000),
          body:new URLSearchParams({grant_type:'authorization_code', code, client_id:client,
            client_secret:secret, redirect_uri:redirect})
        })
        if (!response.ok) return done(502, '未能完成授权，请检查应用配置。')
        const data = await response.json()
        if (!data.access_token || typeof data.access_token !== 'string') return done(502, '授权失败。')
        const ticket = nonce()
        tickets.set(ticket, { token:data.access_token, until:Date.now() + 120000 })
        return done(200, 'TYPC · WorkBuddy 登录码\n\n' + ticket + '\n\n请在两分钟内粘贴回你自己的 CAD 对话窗口。请勿发给其他人。')
      }
      if (req.method === 'POST' && url.pathname === '/exchange') {
        if (req.headers['content-type']?.split(';')[0] !== 'application/json') return done(415, '')
        let body = ''
        for await (const chunk of req) {
          body += chunk
          if (body.length > 256) return done(413, '')
        }
        const {ticket} = JSON.parse(body)
        const item = tickets.get(ticket)
        if (!item || item.until <= Date.now()) return done(403, '')
        tickets.delete(ticket)
        res.setHeader('Content-Type','application/json')
        return done(200, JSON.stringify({access_token:item.token}))
      }
      done(404, '')
    } catch { done(400, '请求未完成。') }
  })
  server.on('close', () => { clearInterval(timer); tickets.clear(); states.clear() })
  return server
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href)
  createAuthServer(process.env).listen(Number(process.env.PORT || 8787), '127.0.0.1')
