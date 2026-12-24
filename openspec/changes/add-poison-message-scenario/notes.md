# Notes

## 2.1 How `rabbitmqadmin publish message` reports routing (2026-12-24)

Run inside the dev lab's `rabbitmq:4.4.2-management` container (rabbitmqadmin 2.35.0), with
`RABBITMQADMIN_USERNAME`/`RABBITMQADMIN_PASSWORD` set from the container's
`RABBITMQ_DEFAULT_USER`/`RABBITMQ_DEFAULT_PASS` and the payload on stdin (`--payload-file -`):

| Case | stdout | Exit code |
|---|---|---|
| Routing key of an existing queue | `Message published and routed successfully` | 0 |
| Routing key no queue has | `Message published but NOT routed` | 0 |
| Wrong password | `Not_Authorized` | 65 |

The exit code is 0 whether or not the message was routed, so the trigger reads the output: "NOT
routed" is its own error, and anything but "routed successfully" (or a non-zero exit) is a failure
that includes rabbitmqadmin's output. The queue-count fallback in design decision 3 isn't needed.
The wrong-password output does not echo the password.

## 2.2 Trigger against the dev lab (2026-12-24)

With the dev lab running from the branch, a temporary scenario folder's `publish.json` with routing
key `settlement` and an unknown `PaymentId` printed "published one message from publish.json to
the queue 'settlement'", and on main's code the message reached `settlement-dead-letter` within
5 s. With routing key `nonsense` the harness exited 1 with "routed it to no queue". The broker's
password appeared in neither output.
