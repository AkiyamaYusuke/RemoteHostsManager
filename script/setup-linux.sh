#!/usr/bin/env bash
# =============================================================================
# setup-linux.sh
#
# 把一台全新的 Linux 主机配置成 Remote Hosts Manager (RHM) 可远程管理的状态：
#   1. OpenSSH 服务端常驻，监听 22/tcp
#   2. 开启公钥认证，并把 Windows 端公钥写入目标用户的 authorized_keys
#   3. 安装并启用 Avahi(mDNS)，让 <主机名>.local 在局域网内可解析
#   4. 在 ufw / firewalld 放行 SSH、mDNS、LLMNR、IGMP 及已运行服务的端口
#
# 设计原则：
#   - 不写死用户名、主机名、IP、网段、发行版；
#   - 可重复执行（幂等）；改动前备份；默认不关闭密码登录；
#   - 所有改动前可用 --dry-run 预览，可用 --check 只检查不改动。
#
# 用法：sudo bash setup-linux.sh --user <用户> --key "<公钥>"
# 详细说明见同目录 README.md
# =============================================================================
set -uo pipefail

SCRIPT_VERSION="1.0.0"
SELF="$(basename "$0")"

# ---------- 颜色与日志 ----------
if [ -t 1 ]; then
    C_RESET=$'\033[0m'; C_INFO=$'\033[36m'; C_OK=$'\033[32m'
    C_WARN=$'\033[33m'; C_ERR=$'\033[31m'; C_DIM=$'\033[2m'
else
    C_RESET=""; C_INFO=""; C_OK=""; C_WARN=""; C_ERR=""; C_DIM=""
fi

info() { printf '%s[rhm]%s %s\n'  "$C_INFO" "$C_RESET" "$*"; }
ok()   { printf '%s[ OK ]%s %s\n' "$C_OK"   "$C_RESET" "$*"; }
warn() { printf '%s[WARN]%s %s\n' "$C_WARN" "$C_RESET" "$*" >&2; }
fail() { printf '%s[FAIL]%s %s\n' "$C_ERR"  "$C_RESET" "$*" >&2; }
die()  { fail "$*"; exit 1; }

usage() {
    cat <<'EOF'
setup-linux.sh — 配置 Linux 主机以支持 RemoteHostsManager 远程管理

用法:
  sudo bash setup-linux.sh [选项]

必填/常用:
  --user NAME          允许登录的 Linux 用户（默认：sudo 发起者，其次当前用户）
  --key "PUBKEY"       Windows 端公钥（ssh-ed25519 AAAA... 或 ssh-rsa AAAA...）
                       可重复传入多个；含空格的整串请用引号包住
  --key-file PATH      从文件读取公钥（一行一个；PATH 为 - 时读 stdin）
  --hostname NAME      设置系统主机名，建议与 RHM 里的「设备名称」一致
  --create-user        如果 --user 指定的用户不存在，则创建（useradd -m -s /bin/bash）

可选:
  --disable-password   关闭 SSH 密码登录（仅在已存在可用公钥时生效）
  --no-mdns            不安装/配置 Avahi(mDNS)
  --no-firewall        完全不动防火墙
  --enable-firewall    如果 ufw/firewalld 已安装但未启用，则启用它（会先放行 SSH）
  --ports LIST         额外放行端口，逗号分隔，可带协议，如 3389,445,5900/udp
  --no-service-ports   不对已运行服务（Samba/RDP/VNC/CUPS）自动放行端口
  --check              只检查当前状态，不做任何改动（建议 sudo 运行）
  --dry-run            只打印将要执行的操作，不落盘
  -y, --yes            保留参数位（当前无交互确认）
  -h, --help           显示本帮助

示例:
  # 最常用：授权 Windows 公钥，并让 RHM 用 <主机名>.local 解析
  sudo bash setup-linux.sh --user alice --key "$(cat id_ed25519.pub)"

  # 改主机名 + 关闭密码登录 + 额外放行 RDP/SMB
  sudo bash setup-linux.sh --user alice --key-file /tmp/id.pub \
       --hostname ubuntu-dev --disable-password --ports 3389,445

  # 只体检
  sudo bash setup-linux.sh --check

退出码:
  0  所有核心条件满足（SSH 服务 + 公钥认证 + 至少一个公钥 + mDNS + 防火墙）
  1  有核心条件未满足，或执行失败
EOF
}

# ---------- 选项 ----------
TARGET_USER=""
KEYS=()
KEY_FILES=()
NEW_HOSTNAME=""
DO_MDNS=1
DO_FIREWALL=1
ENABLE_FIREWALL=0
DO_SERVICE_PORTS=1
DISABLE_PASSWORD=0
CREATE_USER=0
CHECK_ONLY=0
DRY_RUN=0
ASSUME_YES=0
EXTRA_PORTS=""

while [ $# -gt 0 ]; do
    case "$1" in
        --user)            [ $# -ge 2 ] || die "--user 缺少参数"; TARGET_USER=$2; shift 2 ;;
        --key)             [ $# -ge 2 ] || die "--key 缺少参数"; KEYS+=("$2"); shift 2 ;;
        --key-file)        [ $# -ge 2 ] || die "--key-file 缺少参数"; KEY_FILES+=("$2"); shift 2 ;;
        --hostname)        [ $# -ge 2 ] || die "--hostname 缺少参数"; NEW_HOSTNAME=$2; shift 2 ;;
        --ports)           [ $# -ge 2 ] || die "--ports 缺少参数"; EXTRA_PORTS=$2; shift 2 ;;
        --create-user)     CREATE_USER=1; shift ;;
        --disable-password) DISABLE_PASSWORD=1; shift ;;
        --no-mdns)         DO_MDNS=0; shift ;;
        --no-firewall)     DO_FIREWALL=0; shift ;;
        --enable-firewall) ENABLE_FIREWALL=1; shift ;;
        --no-service-ports) DO_SERVICE_PORTS=0; shift ;;
        --check)           CHECK_ONLY=1; shift ;;
        --dry-run)         DRY_RUN=1; shift ;;
        -y|--yes)          ASSUME_YES=1; shift ;;
        -h|--help)         usage; exit 0 ;;
        --)                shift; break ;;
        *)                 die "未知参数：$1（--help 查看用法）" ;;
    esac
done

[ "$#" -eq 0 ] || die "多余的参数：$*（--help 查看用法）"

# ---------- 权限 ----------
if [ "$(id -u)" -ne 0 ]; then
    if [ "$CHECK_ONLY" -eq 1 ]; then
        warn "非 root 运行：sshd 有效配置、防火墙等检查项会跳过（建议 sudo）"
    else
        die "请以 root 运行：sudo bash $SELF --user <用户> --key '<公钥>'"
    fi
fi

run() {
    if [ "$DRY_RUN" -eq 1 ]; then
        info "[dry-run] $*"
        return 0
    fi
    "$@"
}

have() { command -v "$1" >/dev/null 2>&1; }

unit_active() { systemctl is-active --quiet "$1" 2>/dev/null; }

# =============================================================================
# 环境探测
# =============================================================================
OS_PRETTY="unknown"
PKG_MGR=""
SSH_PKG=""
AVAHI_PKG=""
APT_UPDATED=0

detect_os() {
    if [ -r /etc/os-release ]; then
        OS_PRETTY=$(grep -E '^PRETTY_NAME=' /etc/os-release 2>/dev/null | head -n1 | cut -d= -f2- | tr -d '"')
        [ -n "$OS_PRETTY" ] || OS_PRETTY="unknown"
    fi

    if have apt-get; then
        PKG_MGR=apt;     SSH_PKG=openssh-server; AVAHI_PKG=avahi-daemon
    elif have dnf; then
        PKG_MGR=dnf;     SSH_PKG=openssh-server; AVAHI_PKG=avahi
    elif have yum; then
        PKG_MGR=yum;     SSH_PKG=openssh-server; AVAHI_PKG=avahi
    elif have pacman; then
        PKG_MGR=pacman;  SSH_PKG=openssh;        AVAHI_PKG=avahi
    elif have zypper; then
        PKG_MGR=zypper;  SSH_PKG=openssh;        AVAHI_PKG=avahi
    else
        PKG_MGR=""
    fi
}

pkg_install() {
    [ "$#" -gt 0 ] || return 0
    if [ "$DRY_RUN" -eq 1 ]; then
        info "[dry-run] 安装软件包：$*"
        return 0
    fi
    case "$PKG_MGR" in
        apt)
            if [ "$APT_UPDATED" -eq 0 ]; then
                run apt-get update -qq
                APT_UPDATED=1
            fi
            DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends "$@"
            ;;
        dnf)    dnf install -y "$@" ;;
        yum)    yum install -y "$@" ;;
        pacman) pacman -Sy --needed --noconfirm "$@" ;;
        zypper) zypper --non-interactive install "$@" ;;
        *)
            warn "未识别的包管理器，请手动安装：$*"
            return 1
            ;;
    esac
}

# =============================================================================
# 用户解析
# =============================================================================
TARGET_HOME=""
TARGET_SHELL=""
TARGET_GROUP=""
TARGET_UID=""

resolve_user() {
    if [ -z "$TARGET_USER" ]; then
        if [ -n "${SUDO_USER:-}" ] && [ "$SUDO_USER" != "root" ]; then
            TARGET_USER=$SUDO_USER
        else
            TARGET_USER=$(id -un)
        fi
    fi

    if ! getent passwd "$TARGET_USER" >/dev/null 2>&1; then
        if [ "$CHECK_ONLY" -eq 1 ]; then
            warn "用户 $TARGET_USER 不存在"
            return 1
        fi
        if [ "$CREATE_USER" -eq 1 ]; then
            info "创建用户 $TARGET_USER"
            run useradd -m -s /bin/bash "$TARGET_USER" || die "创建用户失败"
            getent passwd "$TARGET_USER" >/dev/null 2>&1 || die "创建后仍找不到用户 $TARGET_USER"
        else
            die "用户 $TARGET_USER 不存在。先创建用户，或加 --create-user 让脚本创建"
        fi
    fi

    TARGET_HOME=$(getent passwd "$TARGET_USER" | cut -d: -f6)
    TARGET_SHELL=$(getent passwd "$TARGET_USER" | cut -d: -f7)
    TARGET_UID=$(id -u "$TARGET_USER" 2>/dev/null || echo "?")
    TARGET_GROUP=$(id -gn "$TARGET_USER" 2>/dev/null || echo "$TARGET_USER")

    case "$TARGET_SHELL" in
        */nologin|*/false|"")
            die "用户 $TARGET_USER 的登录 shell 是 '$TARGET_SHELL'，SSH 无法执行命令。请先：usermod -s /bin/bash $TARGET_USER"
            ;;
    esac

    [ -n "$TARGET_HOME" ] || die "无法确定用户 $TARGET_USER 的家目录"
}

# =============================================================================
# 公钥处理
# =============================================================================
normalize_key() {
    printf '%s' "$1" | tr -d '\r' | sed -E 's/^[[:space:]]+//; s/[[:space:]]+$//'
}

valid_pubkey() {
    local k=$1
    case "$k" in
        ssh-*|ecdsa-sha2-*|sk-ssh-*|sk-ecdsa-*) ;;
        *) return 1 ;;
    esac
    if have ssh-keygen; then
        printf '%s\n' "$k" | ssh-keygen -lf - >/dev/null 2>&1
    else
        return 0
    fi
}

ALL_KEYS=()

add_candidate_key() {
    local k
    k=$(normalize_key "$1")
    [ -n "$k" ] || return 0
    case "$k" in \#*) return 0 ;; esac
    if valid_pubkey "$k"; then
        ALL_KEYS+=("$k")
    else
        warn "忽略无效公钥：$(printf '%s' "$k" | cut -c1-48)..."
    fi
}

collect_keys() {
    local k f line
    for k in ${KEYS[@]+"${KEYS[@]}"}; do
        add_candidate_key "$k"
    done
    for f in ${KEY_FILES[@]+"${KEY_FILES[@]}"}; do
        if [ "$f" = "-" ]; then
            while IFS= read -r line || [ -n "$line" ]; do add_candidate_key "$line"; done
        elif [ -f "$f" ]; then
            while IFS= read -r line || [ -n "$line" ]; do add_candidate_key "$line"; done < "$f"
        else
            warn "公钥文件不存在：$f"
        fi
    done
}

# =============================================================================
# SSH 服务端
# =============================================================================
SSH_UNIT=""
SSHD_MAIN="/etc/ssh/sshd_config"
SSHD_DROPIN_DIR="/etc/ssh/sshd_config.d"
SSHD_DROPIN="$SSHD_DROPIN_DIR/00-rhm.conf"
MAIN_BACKUP=""
DROPIN_BACKUP=""
TS=$(date +%Y%m%d-%H%M%S)

backup_file() {
    local f=$1
    [ -e "$f" ] || return 0
    [ "$DRY_RUN" -eq 1 ] && { info "[dry-run] 备份 $f"; return 0; }
    local b="${f}.rhm.bak.${TS}"
    cp -a "$f" "$b" && info "已备份 $f -> $b"
}

sshd_bin() {
    if have sshd; then command -v sshd; elif [ -x /usr/sbin/sshd ]; then echo /usr/sbin/sshd; else echo ""; fi
}

ssh_unit_name() {
    local u
    for u in ssh sshd; do
        if systemctl list-unit-files "$u.service" 2>/dev/null | grep -q "^$u\.service"; then
            echo "$u"; return 0
        fi
    done
    echo ""
}

setup_ssh_server() {
    if [ -z "$(sshd_bin)" ]; then
        info "安装 OpenSSH 服务端（$SSH_PKG）"
        pkg_install "$SSH_PKG" || die "安装 $SSH_PKG 失败"
    fi

    SSH_UNIT=$(ssh_unit_name)
    if [ -z "$SSH_UNIT" ]; then
        if [ "$DRY_RUN" -eq 1 ]; then
            info "[dry-run] 安装后直接启动 sshd（未找到 systemd 服务）"
        else
            warn "未找到 ssh/sshd systemd 服务，尝试直接启动 sshd"
            if [ -n "$(sshd_bin)" ]; then
                run "$(sshd_bin)" || warn "直接启动 sshd 失败，请手动检查"
            fi
        fi
        return 0
    fi

    info "启用并启动 SSH 服务：$SSH_UNIT"
    run systemctl enable --now "$SSH_UNIT" || warn "启动 $SSH_UNIT 失败，稍后仍会尝试重启"
}

sshd_test() {
    local b
    b=$(sshd_bin)
    [ -n "$b" ] || return 1
    "$b" -t
}

effective_sshd() {
    local key=$1 b
    b=$(sshd_bin)
    [ -n "$b" ] || return 1
    "$b" -T 2>/dev/null | awk -v k="$key" '$1==k {print $2; exit}'
}

apply_sshd_config() {
    if [ "$DISABLE_PASSWORD" -eq 1 ] && [ "$KEY_TOTAL" -eq 0 ]; then
        die "没有任何可用公钥，拒绝关闭密码登录（会把自己锁在门外）"
    fi

    if [ ! -f "$SSHD_MAIN" ]; then
        if [ "$DRY_RUN" -eq 1 ]; then
            info "[dry-run] OpenSSH 尚未安装；实际执行时会写入 $SSHD_DROPIN 并确保 Include"
            return 0
        fi
        die "找不到 $SSHD_MAIN（OpenSSH 服务端可能未正确安装）"
    fi

    local include_ok=0
    if grep -qE '^[[:space:]]*Include[[:space:]]+/etc/ssh/sshd_config\.d/\*\.conf' "$SSHD_MAIN"; then
        include_ok=1
    fi

    if [ "$DRY_RUN" -eq 1 ]; then
        if [ "$DISABLE_PASSWORD" -eq 1 ]; then
            info "[dry-run] 写入 $SSHD_DROPIN（PubkeyAuthentication yes，PasswordAuthentication no）"
        else
            info "[dry-run] 写入 $SSHD_DROPIN（PubkeyAuthentication yes）"
        fi
        [ "$include_ok" -eq 1 ] || info "[dry-run] 在 $SSHD_MAIN 顶部加入 Include $SSHD_DROPIN_DIR/*.conf"
        return 0
    fi

    mkdir -p "$SSHD_DROPIN_DIR"

    if [ "$include_ok" -eq 0 ]; then
        info "在 $SSHD_MAIN 顶部加入 drop-in Include"
        backup_file "$SSHD_MAIN"
        MAIN_BACKUP="${SSHD_MAIN}.rhm.bak.${TS}"
        local tmp
        tmp=$(mktemp)
        {
            echo "# Added by setup-linux.sh ($(date '+%Y-%m-%d %H:%M:%S'))"
            echo "Include $SSHD_DROPIN_DIR/*.conf"
            cat "$SSHD_MAIN"
        } > "$tmp"
        cat "$tmp" > "$SSHD_MAIN" || { rm -f "$tmp"; die "写入 $SSHD_MAIN 失败"; }
        rm -f "$tmp"
    fi

    if [ -e "$SSHD_DROPIN" ]; then
        backup_file "$SSHD_DROPIN"
        DROPIN_BACKUP="${SSHD_DROPIN}.rhm.bak.${TS}"
    fi

    {
        echo "# Managed by RemoteHostsManager setup-linux.sh — 请勿手改，重跑脚本会覆盖"
        echo "PubkeyAuthentication yes"
        if [ "$DISABLE_PASSWORD" -eq 1 ]; then
            echo "PasswordAuthentication no"
        fi
    } > "$SSHD_DROPIN"
    chmod 644 "$SSHD_DROPIN"
    chown root:root "$SSHD_DROPIN" 2>/dev/null || true
    info "已写入 $SSHD_DROPIN"

    if ! sshd_test; then
        fail "sshd 配置校验失败（sshd -t），正在回滚"
        if [ -n "$MAIN_BACKUP" ] && [ -f "$MAIN_BACKUP" ]; then
            cp -a "$MAIN_BACKUP" "$SSHD_MAIN"
            fail "已恢复 $SSHD_MAIN"
        fi
        if [ -n "$DROPIN_BACKUP" ] && [ -f "$DROPIN_BACKUP" ]; then
            cp -a "$DROPIN_BACKUP" "$SSHD_DROPIN"
        else
            rm -f "$SSHD_DROPIN"
        fi
        die "请检查 sshd 配置后重试"
    fi
    ok "sshd 配置校验通过"
}

restart_ssh() {
    [ -n "$SSH_UNIT" ] || return 0
    info "重启 SSH 服务使配置生效"
    run systemctl restart "$SSH_UNIT" || warn "重启 $SSH_UNIT 失败，请运行 journalctl -u $SSH_UNIT 查看原因"
}

# =============================================================================
# authorized_keys
# =============================================================================
AUTH_FILE=""
KEY_ADDED=0
KEY_TOTAL=0

existing_fps() {
    [ -f "$AUTH_FILE" ] || return 0
    ssh-keygen -lf "$AUTH_FILE" 2>/dev/null | awk '{print $2}'
}

count_existing_keys() {
    existing_fps | wc -l | tr -d ' '
}

fix_home_permissions() {
    local hp
    hp=$(stat -c '%a' "$TARGET_HOME" 2>/dev/null || echo "")
    [ -n "$hp" ] || return 0
    if [ $(( 8#$hp & 8#022 )) -ne 0 ]; then
        warn "家目录 $TARGET_HOME 权限为 $hp（组/其他用户可写），sshd StrictModes 会拒绝公钥登录；已调整 go-w"
        run chmod go-w "$TARGET_HOME"
    fi
}

install_authorized_keys() {
    AUTH_FILE="$TARGET_HOME/.ssh/authorized_keys"
    KEY_ADDED=0

    fix_home_permissions

    if [ ! -d "$TARGET_HOME/.ssh" ]; then
        info "创建 $TARGET_HOME/.ssh（700）"
        if [ "$DRY_RUN" -eq 1 ]; then
            info "[dry-run] mkdir -p $TARGET_HOME/.ssh && chmod 700"
        else
            install -d -m 700 -o "$TARGET_USER" -g "$TARGET_GROUP" "$TARGET_HOME/.ssh" || die "创建 .ssh 失败"
        fi
    fi
    [ "$DRY_RUN" -eq 1 ] || chmod 700 "$TARGET_HOME/.ssh"

    if [ ! -e "$AUTH_FILE" ]; then
        info "创建 $AUTH_FILE"
        if [ "$DRY_RUN" -eq 1 ]; then
            info "[dry-run] touch $AUTH_FILE"
        else
            install -m 600 -o "$TARGET_USER" -g "$TARGET_GROUP" /dev/null "$AUTH_FILE" || die "创建 authorized_keys 失败"
        fi
    fi

    local before after fp existing fps
    before=$(count_existing_keys)
    existing=$(existing_fps || true)

    local key
    for key in ${ALL_KEYS[@]+"${ALL_KEYS[@]}"}; do
        fp=$(printf '%s\n' "$key" | ssh-keygen -lf - 2>/dev/null | awk 'NR==1{print $2}')
        if [ -n "$fp" ] && printf '%s\n' "$existing" | grep -Fxq "$fp"; then
            info "公钥已存在：$fp"
            continue
        fi
        # 没有指纹时退化为整行比较
        if [ -z "$fp" ] && [ -f "$AUTH_FILE" ] && grep -Fqx "$key" "$AUTH_FILE"; then
            info "公钥已存在（整行匹配）"
            continue
        fi

        if [ "$DRY_RUN" -eq 1 ]; then
            info "[dry-run] 追加公钥 ${fp:-$key} 到 $AUTH_FILE"
            KEY_ADDED=$((KEY_ADDED + 1))
            continue
        fi

        # 若原文件末尾没有换行，先补一个，避免把两条公钥粘在一起
        if [ -s "$AUTH_FILE" ] && [ "$(tail -c1 "$AUTH_FILE" | wc -l | tr -d ' ')" = "0" ]; then
            printf '\n' >> "$AUTH_FILE"
        fi
        printf '%s\n' "$key" >> "$AUTH_FILE" || warn "追加公钥失败"
        [ -n "$fp" ] && info "已追加公钥：$fp"
        existing="${existing}"$'\n'"${fp:-}"
        KEY_ADDED=$((KEY_ADDED + 1))
    done

    if [ "$DRY_RUN" -eq 1 ]; then
        KEY_TOTAL=$((before + KEY_ADDED))
    else
        chown -R "$TARGET_USER:$TARGET_GROUP" "$TARGET_HOME/.ssh" 2>/dev/null || true
        chmod 700 "$TARGET_HOME/.ssh"
        chmod 600 "$AUTH_FILE"
        if have restorecon; then
            restorecon -R "$TARGET_HOME/.ssh" >/dev/null 2>&1 || true
        fi
        after=$(count_existing_keys)
        KEY_TOTAL=$after
        info "用户 $TARGET_USER 现有 $after 个公钥（本次新增 $KEY_ADDED）"
    fi

    if [ "$KEY_TOTAL" -eq 0 ]; then
        warn "没有可用的公钥。RHM 将以无密钥/未授权状态显示，无法远程执行命令"
        warn "在 Windows 上执行 ssh-keygen -t ed25519，然后重跑本脚本并加 --key-file <id_ed25519.pub>"
    fi
}

# =============================================================================
# 主机名与 mDNS
# =============================================================================
set_system_hostname() {
    local name=$1
    if ! printf '%s' "$name" | grep -qE '^[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?$'; then
        die "主机名 '$name' 不合法：只允许字母、数字、连字符，且不能以连字符开头/结尾"
    fi

    if [ "$(hostname)" = "$name" ]; then
        info "主机名已是 $name"
    else
        info "设置主机名：$(hostname) -> $name"
        if have hostnamectl; then
            run hostnamectl set-hostname "$name" || die "hostnamectl set-hostname 失败"
        else
            run hostname "$name" || warn "运行时修改主机名失败"
            if [ "$DRY_RUN" -eq 0 ]; then
                backup_file /etc/hostname
                printf '%s\n' "$name" > /etc/hostname
            fi
        fi
    fi

    if [ "$DRY_RUN" -eq 1 ]; then
        info "[dry-run] 更新 /etc/hosts 中的 127.0.1.1 主机名映射"
        return 0
    fi

    backup_file /etc/hosts
    if grep -qE '^127\.0\.1\.1[[:space:]]' /etc/hosts; then
        sed -i -E "s/^127\.0\.1\.1[[:space:]]+.*/127.0.1.1\t$name/" /etc/hosts
    else
        printf '127.0.1.1\t%s\n' "$name" >> /etc/hosts
    fi
}

setup_mdns() {
    if ! have avahi-daemon && [ ! -x /usr/sbin/avahi-daemon ]; then
        info "安装 Avahi mDNS（$AVAHI_PKG）"
        pkg_install "$AVAHI_PKG" || { warn "安装 Avahi 失败，<主机名>.local 可能无法解析"; return 0; }
    fi

    if systemctl list-unit-files avahi-daemon.service 2>/dev/null | grep -q '^avahi-daemon\.service'; then
        info "启用并启动 avahi-daemon"
        run systemctl enable --now avahi-daemon.service || warn "启动 avahi-daemon 失败"
    elif have service; then
        run service avahi-daemon start || warn "启动 avahi-daemon 失败"
    else
        warn "未找到 avahi-daemon 的启动方式，请手动启动"
    fi
}

restart_mdns() {
    if [ "$DO_MDNS" -eq 0 ] || [ -z "$NEW_HOSTNAME" ]; then
        return 0
    fi
    info "重启 avahi-daemon 以发布新主机名"
    run systemctl restart avahi-daemon.service 2>/dev/null || true
}

# =============================================================================
# 防火墙
# =============================================================================
UFW_TAG_SSH="rhm-ssh"
UFW_TAG_MDNS="rhm-mdns"
UFW_TAG_IGMP="rhm-igmp"
UFW_TAG_SVC="rhm-service"

ufw_active() {
    have ufw || return 1
    ufw status 2>/dev/null | head -n1 | grep -qiE 'active|激活'
}

# 列出本机非虚拟接口的局域网网段，用来限制 Samba/RDP/VNC 的放行范围
lan_cidrs() {
    ip -o -4 addr show scope global 2>/dev/null \
        | awk '$2 !~ /^(lo|docker|br-|veth|virbr|tun|tap|wg|zt|tailscale|podman)/ {print $4}' \
        | sort -u
}

ufw_add_lan() {
    local port=$1 proto=$2 cidrs c
    cidrs=$(lan_cidrs)
    if [ -z "$cidrs" ]; then
        warn "未识别出局域网网段，$port/$proto 将全局放行"
        run ufw allow "$port/$proto" comment "$UFW_TAG_SVC" || warn "ufw 放行 $port/$proto 失败"
        return 0
    fi
    for c in $cidrs; do
        info "  ufw allow $port/$proto from $c"
        run ufw allow from "$c" to any port "$port" proto "$proto" comment "$UFW_TAG_SVC" \
            || warn "ufw 放行 $port/$proto from $c 失败"
    done
}

port_listening() {
    local p=$1
    if have ss; then
        ss -ltn 2>/dev/null | awk -v p="$p" 'NR>1 {n=split($4,a,":"); if (a[n]==p) f=1} END{exit !f}'
    elif have netstat; then
        netstat -ltn 2>/dev/null | awk -v p="$p" '$4 ~ (":" p "$") {f=1} END{exit !f}'
    else
        return 1
    fi
}

setup_firewall_ufw() {
    if ! ufw_active; then
        if [ "$ENABLE_FIREWALL" -eq 1 ]; then
            warn "ufw 未启用：先放行 SSH，再启用 ufw"
            run ufw allow 22/tcp comment "$UFW_TAG_SSH" || warn "ufw 放行 22/tcp 失败"
            run ufw --force enable || { warn "启用 ufw 失败"; return 0; }
        else
            info "ufw 已安装但未启用，跳过（需要启用请加 --enable-firewall）"
            return 0
        fi
    fi

    info "配置 ufw：SSH / mDNS / LLMNR / IGMP"
    run ufw allow 22/tcp comment "$UFW_TAG_SSH"      || warn "ufw 放行 22/tcp 失败"
    run ufw allow 5353/udp comment "$UFW_TAG_MDNS"   || warn "ufw 放行 5353/udp 失败"
    run ufw allow 5355/udp comment "$UFW_TAG_MDNS"   || warn "ufw 放行 5355/udp 失败"
    run ufw allow from any to any proto igmp comment "$UFW_TAG_IGMP" \
        || warn "ufw 放行 IGMP 失败（语法必须是 from any to any proto igmp）"

    if [ "$DO_SERVICE_PORTS" -eq 1 ]; then
        if port_listening 445 || port_listening 139; then
            info "检测到 Samba，仅对局域网放行 137/138/139/445"
            ufw_add_lan 137 udp
            ufw_add_lan 138 udp
            ufw_add_lan 139 tcp
            ufw_add_lan 445 tcp
        fi
        if port_listening 3389; then
            info "检测到 RDP(xrdp)，仅对局域网放行 3389/tcp"
            ufw_add_lan 3389 tcp
        fi
        if port_listening 5900; then
            info "检测到 VNC，仅对局域网放行 5900/tcp"
            ufw_add_lan 5900 tcp
        fi
        if port_listening 631; then
            info "检测到 CUPS，仅对局域网放行 631/tcp"
            ufw_add_lan 631 tcp
        fi
    fi

    local spec p proto
    if [ -n "$EXTRA_PORTS" ]; then
        local IFS=','
        for spec in $EXTRA_PORTS; do
            spec=$(printf '%s' "$spec" | tr -d '[:space:]')
            [ -n "$spec" ] || continue
            p=${spec%%/*}
            proto=${spec##*/}
            [ "$proto" = "$spec" ] && proto=tcp
            if ! printf '%s' "$p" | grep -qE '^[0-9]+$'; then
                warn "忽略无效端口：$spec"
                continue
            fi
            info "额外放行 $p/$proto（仅局域网）"
            ufw_add_lan "$p" "$proto"
        done
        unset IFS
    fi
}

setup_firewall_firewalld() {
    if ! systemctl is-active --quiet firewalld; then
        if [ "$ENABLE_FIREWALL" -eq 1 ]; then
            warn "firewalld 未启用：启动并启用（默认 zone 需已允许 SSH）"
            run systemctl enable --now firewalld || { warn "启动 firewalld 失败"; return 0; }
        else
            info "firewalld 已安装但未启用，跳过（需要启用请加 --enable-firewall）"
            return 0
        fi
    fi

    info "配置 firewalld：ssh / mdns / LLMNR / IGMP"
    run firewall-cmd --permanent --add-service=ssh || warn "firewalld 放行 ssh 失败"
    run firewall-cmd --permanent --add-service=mdns 2>/dev/null \
        || run firewall-cmd --permanent --add-port=5353/udp || warn "firewalld 放行 mDNS 失败"
    run firewall-cmd --permanent --add-port=5355/udp || warn "firewalld 放行 LLMNR 失败"
    run firewall-cmd --permanent --add-protocol=igmp || warn "firewalld 放行 IGMP 失败"

    if [ "$DO_SERVICE_PORTS" -eq 1 ]; then
        local p
        for p in 137/udp 138/udp 139/tcp 445/tcp 3389/tcp 5900/tcp 631/tcp; do
            port_listening "${p%%/*}" || continue
            info "放行已运行服务端口 $p（默认 zone）"
            run firewall-cmd --permanent --add-port="$p" || warn "firewalld 放行 $p 失败"
        done
    fi

    local spec
    if [ -n "$EXTRA_PORTS" ]; then
        local IFS=','
        for spec in $EXTRA_PORTS; do
            spec=$(printf '%s' "$spec" | tr -d '[:space:]')
            [ -n "$spec" ] || continue
            case "$spec" in */*) ;; *) spec="$spec/tcp" ;; esac
            info "额外放行 $spec（默认 zone）"
            run firewall-cmd --permanent --add-port="$spec" || warn "firewalld 放行 $spec 失败"
        done
        unset IFS
    fi

    run firewall-cmd --reload || warn "firewall-cmd --reload 失败"
}

setup_firewall() {
    if [ "$DO_FIREWALL" -eq 0 ]; then
        info "按参数跳过防火墙配置"
        return 0
    fi

    if ufw_active; then
        setup_firewall_ufw
    elif systemctl is-active --quiet firewalld 2>/dev/null; then
        setup_firewall_firewalld
    elif have ufw; then
        setup_firewall_ufw
    elif have firewall-cmd; then
        setup_firewall_firewalld
    else
        warn "未安装 ufw/firewalld，未改动防火墙"
        warn "如果系统使用其他防火墙，请手动放行：22/tcp、5353/udp、5355/udp、IGMP"
    fi
}

# =============================================================================
# 检查
# =============================================================================
CHECK_FAIL=0
CHECK_WARN=0

chk_ok()   { ok "$*"; }
chk_bad()  { fail "$*"; CHECK_FAIL=$((CHECK_FAIL + 1)); }
chk_warn() { warn "$*"; CHECK_WARN=$((CHECK_WARN + 1)); }

check_ssh() {
    local unit
    unit=$(ssh_unit_name)
    if [ -n "$unit" ] && systemctl is-active --quiet "$unit"; then
        chk_ok "SSH 服务运行中（$unit）"
    elif [ -z "$unit" ] && [ -n "$(sshd_bin)" ]; then
        chk_warn "未找到 SSH systemd 服务，但 sshd 可执行文件存在"
    else
        chk_bad "SSH 服务未运行（应安装 openssh-server 并 enable --now）"
    fi

    if port_listening 22; then
        chk_ok "22/tcp 正在监听"
    else
        chk_bad "22/tcp 未监听（RHM 无法探测/连接）"
    fi

    if [ "$(id -u)" -eq 0 ]; then
        local pk pw pr
        pk=$(effective_sshd pubkeyauthentication)
        if [ "$pk" = "yes" ]; then
            chk_ok "sshd 有效配置：PubkeyAuthentication yes"
        else
            chk_bad "sshd 有效配置：PubkeyAuthentication=${pk:-未知}（需要 yes）"
        fi
        pw=$(effective_sshd passwordauthentication)
        info "sshd 有效配置：PasswordAuthentication=${pw:-默认}"
        if [ "$TARGET_USER" = "root" ]; then
            pr=$(effective_sshd permitrootlogin)
            case "$pr" in
                yes|prohibit-password|without-password) chk_ok "root 登录策略允许公钥：PermitRootLogin=$pr" ;;
                "") chk_warn "无法读取 PermitRootLogin" ;;
                *) chk_bad "PermitRootLogin=$pr，root 无法通过密钥登录" ;;
            esac
        fi
        local au
        au=$(effective_sshd authorizedkeysfile)
        if [ -n "$au" ] && ! printf '%s' "$au" | grep -q '\.ssh/authorized_keys'; then
            chk_warn "AuthorizedKeysFile 被自定义为 '$au'，脚本写入的 ~/.ssh/authorized_keys 可能不生效"
        fi
        local allow
        allow=$(effective_sshd allowusers)
        if [ -n "$allow" ] && ! printf '%s\n' $allow | grep -Fxq "$TARGET_USER"; then
            chk_warn "sshd 配置了 AllowUsers，且不包含 $TARGET_USER"
        fi
    else
        chk_warn "非 root：跳过 sshd -T 有效配置检查"
    fi
}

check_user_and_keys() {
    [ -n "$TARGET_HOME" ] || { chk_bad "用户 $TARGET_USER 不存在"; return; }

    if [ "$TARGET_UID" = "0" ]; then
        chk_warn "使用 root 登录；RHM 也能工作，但更推荐普通用户"
    fi

    AUTH_FILE="$TARGET_HOME/.ssh/authorized_keys"
    local n=0
    if [ -f "$AUTH_FILE" ]; then
        n=$(count_existing_keys)
    fi
    if [ "$n" -gt 0 ]; then
        chk_ok "用户 $TARGET_USER 的 authorized_keys 中有 $n 个公钥"
        ssh-keygen -lf "$AUTH_FILE" 2>/dev/null | sed 's/^/       /'
    else
        chk_bad "用户 $TARGET_USER 没有可用公钥（RHM 会显示「无密钥/未授权」）"
    fi

    local hp ap
    hp=$(stat -c '%a' "$TARGET_HOME" 2>/dev/null || echo "")
    if [ -n "$hp" ] && [ $(( 8#$hp & 8#022 )) -ne 0 ]; then
        chk_bad "家目录 $TARGET_HOME 权限 $hp 允许组/其他用户写入，sshd 会拒绝密钥登录"
    else
        chk_ok "家目录权限正常（${hp:-未知}）"
    fi

    if [ -f "$AUTH_FILE" ]; then
        ap=$(stat -c '%a' "$AUTH_FILE" 2>/dev/null || echo "")
        if [ -n "$ap" ] && [ $(( 8#$ap & 8#022 )) -ne 0 ]; then
            chk_bad "authorized_keys 权限 $ap 过宽（应为 600）"
        else
            chk_ok "authorized_keys 权限正常（${ap:-未知}）"
        fi
    fi
}

# 判断一个解析结果是否是 RHM 能用的地址（RHM 只接受私网 IPv4）
mdns_ip_class() {
    case "$1" in
        198.18.*|198.19.*) echo "fake" ;;      # 代理 fake-ip
        169.254.*|127.*|0.0.0.0) echo "bad" ;; # 链路本地/回环
        fe80:*|*:*) echo "ipv6" ;;             # mDNS 常返回 IPv6 链路本地
        10.*|192.168.*|172.1[6-9].*|172.2[0-9].*|172.3[01].*) echo "ok" ;;
        *) echo "public" ;;
    esac
}

check_mdns() {
    local hn addr i a addrs usable fake
    hn=$(hostname)

    if unit_active avahi-daemon; then
        chk_ok "avahi-daemon 运行中（mDNS）"
    else
        chk_bad "avahi-daemon 未运行（<主机名>.local 可能无法解析）"
    fi

    addrs=""
    for i in 1 2 3; do
        addrs=""
        if have avahi-resolve; then
            a=$(avahi-resolve -n "$hn.local" 2>/dev/null | awk 'NR==1{print $2}')
            [ -n "$a" ] && addrs="$addrs $a"
        fi
        a=$(getent hosts "$hn.local" 2>/dev/null | awk 'NR==1{print $1}')
        [ -n "$a" ] && addrs="$addrs $a"
        [ -n "$addrs" ] && break
        sleep 1
    done

    usable=""
    fake=""
    for addr in $addrs; do
        case "$(mdns_ip_class "$addr")" in
            ok|ipv6) usable=$addr ;;
            fake)    fake=$addr ;;
        esac
    done

    if [ -n "$usable" ]; then
        chk_ok "本机可解析 $hn.local -> $usable"
    elif [ -n "$fake" ]; then
        chk_warn "解析到 $fake 是代理 fake-ip（198.18/16），RHM 会过滤；mDNS 可能未真正生效，或本机 DNS 被代理接管"
    else
        chk_warn "本机暂时无法解析 $hn.local（若 Windows 端能解析可忽略；需安装 nss-mdns/avahi-utils 才能本机验证）"
    fi

    info "RHM 设备应使用：名称='$hn'，主机名='$hn.local'"
}

check_firewall() {
    if ufw_active; then
        local out
        out=$(ufw status 2>/dev/null)
        if printf '%s\n' "$out" | grep -E '^22(/tcp)?[[:space:]]+ALLOW' | grep -qv 'v6'; then
            chk_ok "ufw 已放行 22/tcp"
        else
            chk_bad "ufw 已启用但未放行 22/tcp"
        fi
        if printf '%s\n' "$out" | grep -qE '^5353/udp[[:space:]]+ALLOW'; then
            chk_ok "ufw 已放行 5353/udp（mDNS）"
        else
            chk_bad "ufw 未放行 5353/udp（.local 解析会被拦）"
        fi
        if printf '%s\n' "$out" | grep -qi 'igmp'; then
            chk_ok "ufw 已放行 IGMP（维持 mDNS 多播组）"
        else
            chk_warn "ufw 未放行 IGMP，长期运行后 .local 可能间歇失效"
        fi
    elif systemctl is-active --quiet firewalld 2>/dev/null; then
        local svc ports
        svc=$(firewall-cmd --list-services 2>/dev/null || true)
        ports=$(firewall-cmd --list-ports 2>/dev/null || true)
        if printf '%s' "$svc" | grep -qw ssh; then
            chk_ok "firewalld 已放行 ssh"
        else
            chk_bad "firewalld 未放行 ssh"
        fi
        if printf '%s' "$svc" | grep -qw mdns || printf '%s' "$ports" | grep -qw '5353/udp'; then
            chk_ok "firewalld 已放行 mDNS"
        else
            chk_bad "firewalld 未放行 mDNS"
        fi
    else
        chk_warn "未检测到已启用的 ufw/firewalld；若存在其他防火墙，请确认放行 22/tcp"
    fi

    if [ "$DO_SERVICE_PORTS" -eq 1 ]; then
        local p name
        for p in 445 3389 5900; do
            if port_listening "$p"; then
                case "$p" in
                    445) name="Samba" ;;
                    3389) name="RDP" ;;
                    5900) name="VNC" ;;
                esac
                info "检测到 $name 监听 $p（RHM 详情页会显示该服务）"
            fi
        done
    fi
}

run_checks() {
    CHECK_FAIL=0
    CHECK_WARN=0
    local hn
    hn=$(hostname)

    info "============================================================"
    info "RHM 远程管理条件检查"
    info "系统    ：${OS_PRETTY:-unknown}"
    info "主机名  ：$hn"
    info "用户    ：${TARGET_USER:-?}（uid=${TARGET_UID:-?}，home=${TARGET_HOME:-?}）"
    info "地址    ：$(ip -o -4 addr show scope global 2>/dev/null | awk '{printf "%s(%s) ", $2, $4}')"
    info "============================================================"

    check_ssh
    check_user_and_keys
    check_mdns
    check_firewall

    echo
    if [ "$CHECK_FAIL" -eq 0 ]; then
        ok "核心条件全部满足（$CHECK_WARN 条提示）"
        echo
        info "Windows 端验证（在 PowerShell 中执行）："
        echo "    ssh -o BatchMode=yes -o NumberOfPasswordPrompts=0 $TARGET_USER@$hn.local \"echo RHM_OK\""
        info "RHM 中：设备名称填 '$hn'，主机名填 '$hn.local'，SSH 用户填 '$TARGET_USER'"
        return 0
    else
        fail "有 $CHECK_FAIL 项核心条件未满足（另有 $CHECK_WARN 条提示）"
        return 1
    fi
}

# =============================================================================
# 主流程
# =============================================================================
main() {
    detect_os

    if [ "$CHECK_ONLY" -eq 1 ]; then
        info "检查模式：不做任何改动"
        resolve_user || true
        run_checks
        exit $?
    fi

    info "============================================================"
    info "RemoteHostsManager 远程主机配置 v$SCRIPT_VERSION"
    info "系统：${OS_PRETTY:-unknown}${PKG_MGR:+　包管理器：$PKG_MGR}"
    info "============================================================"

    [ "$DRY_RUN" -eq 1 ] && warn "dry-run 模式：只打印操作，不修改系统"

    resolve_user
    collect_keys

    info "目标用户：$TARGET_USER（uid=$TARGET_UID，home=$TARGET_HOME）"

    setup_ssh_server
    # 先写公钥、后改 sshd：--disable-password 只有在确认已有公钥时才允许生效
    install_authorized_keys
    apply_sshd_config

    if [ "$DISABLE_PASSWORD" -eq 1 ]; then
        warn "已关闭 SSH 密码登录：不要断开当前会话，先在 Windows 上用密钥另开一个终端验证成功后再关闭"
    fi

    if [ -n "$NEW_HOSTNAME" ]; then
        set_system_hostname "$NEW_HOSTNAME"
    fi

    if [ "$DO_MDNS" -eq 1 ]; then
        setup_mdns
        restart_mdns
    else
        info "按参数跳过 mDNS（RHM 将无法通过 <主机名>.local 自动解析）"
    fi

    restart_ssh
    setup_firewall

    # avahi/sshd 重启需要一点时间，给解析和监听留出余量
    [ "$DRY_RUN" -eq 0 ] && sleep 2

    run_checks
}

main "$@"
