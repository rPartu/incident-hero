# load-generation Specification

## Purpose

Drives steady, configurable payment traffic through the lab, so faults show up under load and
every recording includes a healthy baseline to compare against.

## Requirements

### Requirement: Steady configurable load
The load generator SHALL send payments at a configured rate regardless of response times.

#### Scenario: Configured rate
- **WHEN** the rate is set to 20 payments per second
- **THEN** payments-api receives about 20 requests per second over a 5-minute window

### Requirement: Healthy baseline
With no fault active, the lab SHALL stay within baseline limits under default load.

#### Scenario: Ten quiet minutes
- **WHEN** the lab runs for 10 minutes at default load with no fault
- **THEN** the error rate stays below 1% and p95 latency stays under 500 ms
