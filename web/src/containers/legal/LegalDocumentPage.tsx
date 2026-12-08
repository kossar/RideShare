import { Box, Card, CardContent, Container, Divider, Link, Stack, Typography } from "@mui/material";
import { Link as RouterLink } from "react-router-dom";

export interface LegalSection {
  title: string;
  body: string;
}

interface LegalDocumentPageProps {
  title: string;
  lastUpdated: string;
  intro: string;
  sections: LegalSection[];
  relatedLink: {
    to: string;
    label: string;
  };
}

export default function LegalDocumentPage({
  title,
  lastUpdated,
  intro,
  sections,
  relatedLink,
}: LegalDocumentPageProps) {
  return (
    <Container maxWidth="md" sx={{ my: 5 }}>
      <Card>
        <CardContent sx={{ p: { xs: 3, sm: 4 } }}>
          <Typography variant="h4" component="h1" gutterBottom>
            {title}
          </Typography>
          <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
            {lastUpdated}
          </Typography>
          <Typography variant="body1" sx={{ mb: 3 }}>
            {intro}
          </Typography>
          <Divider sx={{ mb: 3 }} />
          <Stack spacing={3}>
            {sections.map((section) => (
              <Box key={section.title} component="section">
                <Typography variant="h6" component="h2" gutterBottom>
                  {section.title}
                </Typography>
                <Typography variant="body1" color="text.secondary">
                  {section.body}
                </Typography>
              </Box>
            ))}
          </Stack>
          <Divider sx={{ my: 3 }} />
          <Link component={RouterLink} to={relatedLink.to} underline="hover">
            {relatedLink.label}
          </Link>
        </CardContent>
      </Card>
    </Container>
  );
}
