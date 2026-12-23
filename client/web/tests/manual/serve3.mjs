import http from 'node:http'; import fs from 'node:fs'; import path from 'node:path';
const web=process.argv[2], port=+process.argv[3]; const T={'.html':'text/html; charset=utf-8','.css':'text/css','.svg':'image/svg+xml','.png':'image/png','.js':'text/javascript','.json':'application/json'};
http.createServer((q,r)=>{ const p=decodeURIComponent(q.url.split('?')[0]); let f=null;
 if(p.startsWith('/js/')) f=path.join(web,'public',p); else if(p.startsWith('/vendor/three/')) f=path.join(web,'node_modules/three',p.slice(14)); else if(fs.existsSync(path.join(web,'public',p))&&p!=='/') f=path.join(web,'public',p);
 if(f){ fs.readFile(f,(e,b)=>{ if(e){r.writeHead(404).end();return;} r.writeHead(200,{'Content-Type':T[path.extname(f)]??'application/octet-stream'}).end(b); }); return; }
 const o=http.request({method:q.method,host:'127.0.0.1',port:8080,path:q.url,headers:{...q.headers,host:'127.0.0.1:8080',...(q.headers.origin?{origin:'http://127.0.0.1:8080'}:{})}},x=>{r.writeHead(x.statusCode,x.headers);x.pipe(r);}).on('error',()=>{ if(!r.headersSent) r.writeHead(502); r.end(); }); q.pipe(o);
}).on('upgrade',(q,sock,head)=>{ const h={...q.headers,host:'127.0.0.1:8080'}; if(h.origin) h.origin='http://127.0.0.1:8080';
 const u=http.request({host:'127.0.0.1',port:8080,path:q.url,headers:h}); u.on('error',()=>sock.destroy());
 u.on('response',x=>{ console.log('relay answered',x.statusCode); sock.destroy(); });
 u.on('upgrade',(x,s2,h2)=>{ sock.write('HTTP/1.1 101 Switching Protocols\r\n'+Object.entries(x.headers).map(([k,v])=>`${k}: ${v}`).join('\r\n')+'\r\n\r\n'); if(h2.length) sock.write(h2); if(head.length) s2.write(head); s2.pipe(sock).pipe(s2); s2.on('error',()=>sock.destroy()); sock.on('error',()=>s2.destroy()); }); u.end();
}).listen(port,'127.0.0.1');
