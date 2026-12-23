# Web Docker 镜像（Nginx 静态托管）

## 1. 前置：先发布 Web 端
Web 端项目位于：
- `EconomicEvaluation.Client.Browser/EconomicEvaluation.Client.Browser.csproj`

方式 A（推荐）：发布到固定目录

```powershell
dotnet publish .\EconomicEvaluation.Client.Browser\EconomicEvaluation.Client.Browser.csproj -c Release -o .\artifacts\publish\browser
```

发布后，静态资源目录应为：
- `.\artifacts\publish\browser\wwwroot\`

方式 B：使用默认输出目录（以本地实际为准）
- `.\EconomicEvaluation.Client.Browser\bin\Release\net10.0-browser\wwwroot\`

## 2. 准备 Docker 构建上下文（拷贝 wwwroot）
将发布产物的 `wwwroot` 复制到本目录的 `site/`：

```powershell
Remove-Item -Recurse -Force .\Docker\Web\site -ErrorAction SilentlyContinue
Copy-Item -Recurse -Force .\artifacts\publish\browser\wwwroot .\Docker\Web\site
```

期望目录结构：
- `Docker/Web/site/index.html`
- `Docker/Web/site/main.js`
- `Docker/Web/site/_framework/`
- `Docker/Web/site/Configuration/economic_evaluation.config`

## 3. 构建镜像
在仓库根目录执行：

```powershell
docker build -f .\Docker\Web\Dockerfile -t economicevaluation-web:local .\Docker\Web
```

## 4. 运行容器

### 4.1 本地直接访问

```powershell
New-Item -ItemType Directory -Force .\Docker\Web\logs | Out-Null
docker run --rm -p 8080:80 --name economicevaluation-web -v ${PWD}\Docker\Web\logs:/var/log/nginx economicevaluation-web:local
```

访问：
- http://localhost:8080/

### 4.2 内网透传/公网访问（推荐）
如果内网透传入口本身就是这个 Web 容器前面的 Nginx，推荐保持：
- `SERVER_BASE_URL=__ORIGIN__`：浏览器运行时自动取当前访问页面的同源地址
- `API_PROXY_PASS`：容器内 Nginx 要反代到的真实后端地址

示例：

```powershell
New-Item -ItemType Directory -Force .\Docker\Web\logs | Out-Null
docker run -d `
  --restart unless-stopped `
  -p 8080:80 `
  --name economicevaluation-web `
  -e SERVER_BASE_URL=__ORIGIN__ `
  -e API_PROXY_PASS=http://host.docker.internal:5277 `
  -e REQUEST_TIMEOUT_SECONDS=1200 `
  -v ${PWD}\Docker\Web\logs:/var/log/nginx `
  economicevaluation-web:local
```

说明：
- `SERVER_BASE_URL=__ORIGIN__` 时，浏览器运行时会自动替换成当前页面的 `scheme://host[:port]`
- `SERVER_BASE_URL` 会在容器启动时写入 `Configuration/economic_evaluation.config`
- `API_PROXY_PASS` 会让 `nginx` 代理 `/login`、`/get-tokens`、`/templates/`、`/api/`、`/LLM/`
- 前端与接口走同源地址，避免再请求到访客机器自己的 `localhost`
- 如果你的后端也已经直接挂在同一个外层 Nginx 下，可以继续保留 `SERVER_BASE_URL=__ORIGIN__`
- 只有在必须固定某个外部地址时，才把 `SERVER_BASE_URL` 改成明确的公网 URL

### 4.3 使用 Compose
先复制环境变量示例文件：

```powershell
Copy-Item .\Docker\Web\.env.example .\Docker\Web\.env
```

然后按实际情况修改 `Docker\Web\.env` 中的：
- `SERVER_BASE_URL`
- `API_PROXY_PASS`
- `WEB_PORT`

建议：
- 内网透传访问 Web 时，`SERVER_BASE_URL` 保持 `__ORIGIN__`
- `API_PROXY_PASS` 改成 Web 容器实际可访问到的后端地址

启动：

```powershell
docker compose -f .\Docker\Web\compose.yaml up -d --build
```

### 4.4 后期移植到服务器固定地址
如果后期不再使用 `__ORIGIN__`，而是准备固定绑定到某个服务器地址或域名，建议按下面方式调整：

适用场景：
- 前端固定部署在某台服务器上，对外地址长期不变
- 后端接口统一固定走某个公网 IP、内网固定 IP 或正式域名
- 不希望浏览器按当前访问入口自动推导地址

推荐做法：
- `SERVER_BASE_URL` 改成固定地址，例如 `http://192.168.1.100`、`http://10.0.0.8:8080` 或 `https://demo.example.com`
- `API_PROXY_PASS` 改成 Web 容器实际可访问到的后端地址
- 如果前端和后端最终都走同一个外层 Nginx/网关，`SERVER_BASE_URL` 建议写成最终用户访问的统一地址，而不是容器内部地址

示例一：前后端都通过同一个正式域名对外提供

```powershell
docker run -d `
  --restart unless-stopped `
  -p 8080:80 `
  --name economicevaluation-web `
  -e SERVER_BASE_URL=https://demo.example.com `
  -e API_PROXY_PASS=http://host.docker.internal:5277 `
  -e REQUEST_TIMEOUT_SECONDS=1200 `
  -v ${PWD}\Docker\Web\logs:/var/log/nginx `
  economicevaluation-web:local
```

示例二：前端固定部署在服务器 `192.168.1.100`，后端固定在 `192.168.1.101:8080`

```powershell
docker run -d `
  --restart unless-stopped `
  -p 8080:80 `
  --name economicevaluation-web `
  -e SERVER_BASE_URL=http://192.168.1.100 `
  -e API_PROXY_PASS=http://192.168.1.101:8080 `
  -e REQUEST_TIMEOUT_SECONDS=1200 `
  -v ${PWD}\Docker\Web\logs:/var/log/nginx `
  economicevaluation-web:local
```

使用固定地址时的注意事项：
- `SERVER_BASE_URL` 必须写“浏览器实际可访问到”的地址，不能写成 `http://server:8080`、`http://web:80` 这类容器内地址
- 如果用户通过 `https://` 访问页面，`SERVER_BASE_URL` 也应优先使用 `https://`，避免浏览器因混合内容阻止请求
- 如果后端仍由当前 Web 容器内的 Nginx 反向代理，前端请求地址通常仍建议写成统一对外地址，避免浏览器直连到后端宿主机端口
- 修改 `.env` 或启动参数后，需要重新创建容器使运行时配置生效
- 若浏览器此前缓存过旧版入口脚本，迁移后建议让用户执行一次强制刷新

Compose 场景建议：
- `Docker\Web\.env` 中把 `SERVER_BASE_URL=__ORIGIN__` 改成固定地址
- `API_PROXY_PASS` 改成服务器上 Web 容器实际能访问到的后端地址
- 修改后执行：

```powershell
docker compose -f .\Docker\Web\compose.yaml up -d --build
```

## 5. Nginx / 容器说明
配置文件：
- `Docker/Web/nginx/default.conf.template`
- `Docker/Web/docker-entrypoint.d/40-configure-runtime.sh`

包含的关键点：
- SPA 回退：`try_files $uri $uri/ /index.html;`
- WASM MIME：`nginx:alpine` 默认 `mime.types` 已包含 `application/wasm` 映射（若你的基础镜像缺失，可在 `types` 中补充）
- 预压缩文件：`gzip_static on;`（若发布产物中包含 `.gz` 文件，可直接被 Nginx 命中）
- 运行时配置注入：容器启动时会按环境变量重写 `ServerBaseUrl`
- API 反代：容器启动时可按 `API_PROXY_PASS` 自动生成反向代理配置
- 缓存策略：
  - `/_framework/`：强缓存（通常文件名带 hash）
  - `/index.html`：`no-store`（确保前端更新能及时生效）
  - `/main.js`：`no-store`（避免入口脚本被浏览器或网关缓存后继续引用旧运行时）
  - `/Configuration/economic_evaluation.config`：`no-store`（便于运维替换配置）
- Web 端 logs 持久化（挂接 logs 文件）：
  - 访问/错误日志写入容器内 `/var/log/nginx/`，通过 `-v <host>:/var/log/nginx` 挂载到宿主机持久化
  - 主要文件：
    - `access.log`：静态资源与页面访问日志
    - `error.log`：Nginx 错误日志
    - `client-logs.log`：`/api/client-logs` 上报日志（包含请求 body，日志量可能较大）
  - `/api/client-logs`：提供 204 兜底接收（避免前端上报因无后端而失败）

## 6. 验证
### 6.1 验证 wasm Content-Type
浏览器打开开发者工具 Network：
- `_framework/*.wasm` 返回 200
- `Content-Type: application/wasm`

### 6.2 验证 /api/client-logs 兜底

```powershell
curl -X POST http://localhost:8080/api/client-logs -H "Content-Type: application/json" -d "[]"
```

期望：
- HTTP 204
- 宿主机 `Docker/Web/logs/client-logs.log` 中出现该请求记录

### 6.3 验证内网透传场景
- 打开透传域名后，登录页底部“服务器”应显示当前透传域名，而不是 `http://localhost`
- 浏览器 Network 中 `/login`、`/templates/...`、`/LLM/...` 请求应指向透传域名
- 容器日志中应出现 `[economicevaluation-web] ServerBaseUrl updated to:` 与 `nginx API proxy enabled:` 提示
