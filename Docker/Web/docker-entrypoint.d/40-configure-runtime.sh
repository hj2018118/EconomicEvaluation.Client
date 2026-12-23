#!/bin/sh
set -eu

SITE_CONFIG="/usr/share/nginx/html/Configuration/economic_evaluation.config"
NGINX_TEMPLATE="/etc/nginx/templates/default.conf.template"
NGINX_CONFIG="/etc/nginx/conf.d/default.conf"
REQUEST_TIMEOUT_SECONDS="${REQUEST_TIMEOUT_SECONDS:-1200}"
SERVER_BASE_URL="${SERVER_BASE_URL:-}"
API_PROXY_PASS="${API_PROXY_PASS:-}"
DEFAULT_SERVER_BASE_URL="__ORIGIN__"

log() {
    echo "[economicevaluation-web] $*"
}

escape_sed_replacement() {
    printf '%s' "$1" | sed -e 's/[\/&]/\\&/g'
}

update_site_config() {
    if [ ! -f "$SITE_CONFIG" ]; then
        log "site config not found: $SITE_CONFIG"
        return
    fi

    if [ ! -w "$SITE_CONFIG" ]; then
        log "site config is read-only, skip runtime update: $SITE_CONFIG"
        return
    fi

    runtime_server_base_url="$SERVER_BASE_URL"
    if [ -z "$runtime_server_base_url" ]; then
        runtime_server_base_url="$DEFAULT_SERVER_BASE_URL"
        log "SERVER_BASE_URL is empty; use browser origin at runtime."
    fi

    escaped_value="$(escape_sed_replacement "$runtime_server_base_url")"
    if sed -i "s#<add key=\"ServerBaseUrl\" value=\"[^\"]*\" />#<add key=\"ServerBaseUrl\" value=\"$escaped_value\" />#" "$SITE_CONFIG"; then
        log "ServerBaseUrl updated to: $runtime_server_base_url"
    else
        log "failed to update site config, keep mounted value as-is: $SITE_CONFIG"
    fi
}

write_proxy_block() {
    block_file="$1"

    if [ -z "$API_PROXY_PASS" ]; then
        : > "$block_file"
        log "API_PROXY_PASS is empty; nginx will only serve static files."
        return
    fi

    cat > "$block_file" <<EOF
    location = /login {
        proxy_pass ${API_PROXY_PASS};
        proxy_http_version 1.1;
        proxy_set_header Host \$http_host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_set_header X-Forwarded-Host \$http_host;
        proxy_buffering off;
        proxy_request_buffering off;
        proxy_read_timeout ${REQUEST_TIMEOUT_SECONDS}s;
        proxy_send_timeout ${REQUEST_TIMEOUT_SECONDS}s;
    }

    location = /get-tokens {
        proxy_pass ${API_PROXY_PASS};
        proxy_http_version 1.1;
        proxy_set_header Host \$http_host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_set_header X-Forwarded-Host \$http_host;
        proxy_buffering off;
        proxy_request_buffering off;
        proxy_read_timeout ${REQUEST_TIMEOUT_SECONDS}s;
        proxy_send_timeout ${REQUEST_TIMEOUT_SECONDS}s;
    }

    location = /save-project-file {
        proxy_pass ${API_PROXY_PASS};
        proxy_http_version 1.1;
        proxy_set_header Host \$http_host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_set_header X-Forwarded-Host \$http_host;
        proxy_buffering off;
        proxy_request_buffering off;
        proxy_read_timeout ${REQUEST_TIMEOUT_SECONDS}s;
        proxy_send_timeout ${REQUEST_TIMEOUT_SECONDS}s;
    }

    location ^~ /templates/ {
        proxy_pass ${API_PROXY_PASS};
        proxy_http_version 1.1;
        proxy_set_header Host \$http_host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_set_header X-Forwarded-Host \$http_host;
        proxy_buffering off;
        proxy_request_buffering off;
        proxy_read_timeout ${REQUEST_TIMEOUT_SECONDS}s;
        proxy_send_timeout ${REQUEST_TIMEOUT_SECONDS}s;
    }

    location ^~ /user/templates/ {
        proxy_pass ${API_PROXY_PASS};
        proxy_http_version 1.1;
        proxy_set_header Host \$http_host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_set_header X-Forwarded-Host \$http_host;
        proxy_buffering off;
        proxy_request_buffering off;
        proxy_read_timeout ${REQUEST_TIMEOUT_SECONDS}s;
        proxy_send_timeout ${REQUEST_TIMEOUT_SECONDS}s;
    }

    location ^~ /api/ {
        proxy_pass ${API_PROXY_PASS};
        proxy_http_version 1.1;
        proxy_set_header Host \$http_host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_set_header X-Forwarded-Host \$http_host;
        proxy_buffering off;
        proxy_request_buffering off;
        proxy_read_timeout ${REQUEST_TIMEOUT_SECONDS}s;
        proxy_send_timeout ${REQUEST_TIMEOUT_SECONDS}s;
    }

    location ^~ /LLM/ {
        proxy_pass ${API_PROXY_PASS};
        proxy_http_version 1.1;
        proxy_set_header Host \$http_host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_set_header X-Forwarded-Host \$http_host;
        proxy_buffering off;
        proxy_request_buffering off;
        proxy_read_timeout ${REQUEST_TIMEOUT_SECONDS}s;
        proxy_send_timeout ${REQUEST_TIMEOUT_SECONDS}s;
    }
EOF

    log "nginx API proxy enabled: $API_PROXY_PASS"
}

render_nginx_config() {
    if [ ! -f "$NGINX_TEMPLATE" ]; then
        log "nginx template not found: $NGINX_TEMPLATE"
        exit 1
    fi

    proxy_block_file="$(mktemp)"
    trap 'rm -f "$proxy_block_file"' EXIT

    write_proxy_block "$proxy_block_file"

    awk -v proxy_block_file="$proxy_block_file" '
        BEGIN {
            proxy = ""
            while ((getline line < proxy_block_file) > 0) {
                proxy = proxy line ORS
            }
            close(proxy_block_file)
        }
        /__API_PROXY_LOCATIONS__/ {
            printf "%s", proxy
            next
        }
        { print }
    ' "$NGINX_TEMPLATE" > "$NGINX_CONFIG"
}

update_site_config
render_nginx_config
