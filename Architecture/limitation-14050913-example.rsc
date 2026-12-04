# 2026-12-04 20:41:43 by RouterOS 7.21.4
# system id = w1eULlguE/E
#
/user-manager limitation
add download-limit=0B name=limit-traffic-40G-16M rate-limit-burst-rx=0B \
    rate-limit-burst-threshold-rx=0B rate-limit-burst-threshold-tx=0B \
    rate-limit-burst-time-rx=0s rate-limit-burst-time-tx=0s \
    rate-limit-burst-tx=0B rate-limit-min-rx=0B rate-limit-min-tx=0B \
    rate-limit-priority=0 rate-limit-rx=16000000B rate-limit-tx=16000000B \
    reset-counters-interval=disabled reset-counters-start-time=\
    "1970-01-01 00:00:00" transfer-limit=42949672960B upload-limit=0B \
    uptime-limit=0s
add download-limit=0B name=limit-speed-open-8to4 rate-limit-burst-rx=8000000B \
    rate-limit-burst-threshold-rx=4000000B rate-limit-burst-threshold-tx=\
    4000000B rate-limit-burst-time-rx=20s rate-limit-burst-time-tx=20s \
    rate-limit-burst-tx=8000000B rate-limit-min-rx=0B rate-limit-min-tx=0B \
    rate-limit-priority=0 rate-limit-rx=4000000B rate-limit-tx=4000000B \
    reset-counters-interval=disabled reset-counters-start-time=\
    "1970-01-01 00:00:00" transfer-limit=0B upload-limit=0B uptime-limit=0s
add download-limit=0B name=limit-speed-static-8M rate-limit-burst-rx=0B \
    rate-limit-burst-threshold-rx=0B rate-limit-burst-threshold-tx=0B \
    rate-limit-burst-time-rx=0s rate-limit-burst-time-tx=0s \
    rate-limit-burst-tx=0B rate-limit-min-rx=0B rate-limit-min-tx=0B \
    rate-limit-priority=0 rate-limit-rx=8000000B rate-limit-tx=8000000B \
    reset-counters-interval=disabled reset-counters-start-time=\
    "1970-01-01 00:00:00" transfer-limit=0B upload-limit=0B uptime-limit=0s
add download-limit=0B name=no-limit rate-limit-burst-rx=0B \
    rate-limit-burst-threshold-rx=0B rate-limit-burst-threshold-tx=0B \
    rate-limit-burst-time-rx=0s rate-limit-burst-time-tx=0s \
    rate-limit-burst-tx=0B rate-limit-min-rx=0B rate-limit-min-tx=0B \
    rate-limit-priority=0 rate-limit-rx=0B rate-limit-tx=0B \
    reset-counters-interval=disabled reset-counters-start-time=\
    "1970-01-01 00:00:00" transfer-limit=0B upload-limit=0B uptime-limit=0s
add download-limit=0B name=limit-speed-static-4M rate-limit-burst-rx=0B \
    rate-limit-burst-threshold-rx=0B rate-limit-burst-threshold-tx=0B \
    rate-limit-burst-time-rx=0s rate-limit-burst-time-tx=0s \
    rate-limit-burst-tx=0B rate-limit-min-rx=0B rate-limit-min-tx=0B \
    rate-limit-priority=0 rate-limit-rx=4000000B rate-limit-tx=4000000B \
    reset-counters-interval=disabled reset-counters-start-time=\
    "1970-01-01 00:00:00" transfer-limit=0B upload-limit=0B uptime-limit=0s
add download-limit=0B name=limit-speed-static-16M rate-limit-burst-rx=0B \
    rate-limit-burst-threshold-rx=0B rate-limit-burst-threshold-tx=0B \
    rate-limit-burst-time-rx=0s rate-limit-burst-time-tx=0s \
    rate-limit-burst-tx=0B rate-limit-min-rx=0B rate-limit-min-tx=0B \
    rate-limit-priority=0 rate-limit-rx=16000000B rate-limit-tx=16000000B \
    reset-counters-interval=disabled reset-counters-start-time=\
    "1970-01-01 00:00:00" transfer-limit=0B upload-limit=0B uptime-limit=0s
add download-limit=0B name=limit-speed-open-4to2 rate-limit-burst-rx=4000000B \
    rate-limit-burst-threshold-rx=2000000B rate-limit-burst-threshold-tx=\
    2000000B rate-limit-burst-time-rx=20s rate-limit-burst-time-tx=20s \
    rate-limit-burst-tx=4000000B rate-limit-min-rx=0B rate-limit-min-tx=0B \
    rate-limit-priority=0 rate-limit-rx=2000000B rate-limit-tx=2000000B \
    reset-counters-interval=disabled reset-counters-start-time=\
    "1970-01-01 00:00:00" transfer-limit=0B upload-limit=0B uptime-limit=0s
