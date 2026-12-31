import { test } from 'node:test'
import assert from 'node:assert/strict'
import { createAuthServer } from './auth.mjs'

test('browser-bound OAuth state and one-use CAD exchange', async t => {
  const server = createAuthServer({WB_ORIGIN:'https://example.org', WB_CLIENT_ID:'test', WB_CLIENT_SECRET:'test-only'},
    async (url, init) => {
      assert.equal(url,'https://www.workbuddy.cn/openapi/v2/token')
      assert.equal(init.body.get('redirect_uri'),'https://example.org/callback')
      assert.equal(init.body.get('code'),'mock')
      return Response.json({access_token:'mock-access',refresh_token:'ignore'})
    })
  await new Promise(resolve => server.listen(0,'127.0.0.1',resolve))
  t.after(() => server.close())
  const base = 'http://127.0.0.1:' + server.address().port
  const login = await fetch(base+'/login',{redirect:'manual'})
  const auth = new URL(login.headers.get('location'))
  assert.equal(auth.origin,'https://www.workbuddy.cn')
  assert.equal(auth.searchParams.get('prompt'),'consent')
  assert.ok(!auth.searchParams.has('client_secret'))
  const callback = base+'/callback?code=mock&state='+auth.searchParams.get('state')
  assert.equal((await fetch(callback)).status,403)
  const options = {headers:{cookie:login.headers.get('set-cookie').split(';')[0]}}
  const html = await (await fetch(callback,options)).text()
  assert.ok(!html.includes('mock-access'))
  assert.equal((await fetch(callback,options)).status,403)
  const ticket = html.match(/[A-Za-z0-9_-]{32}/)[0]
  const exchange = () => fetch(base+'/exchange',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({ticket})})
  assert.deepEqual(await (await exchange()).json(),{access_token:'mock-access'})
  assert.equal((await exchange()).status,403)
})
